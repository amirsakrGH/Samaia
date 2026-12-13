using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Samaia.App.ViewModels;
using Samaia.App.Localization;
using Samaia.Audio.Decoders;
using Samaia.Audio.DSP;
using Samaia.Audio.Export;
using Samaia.Audio.Playback;
using Samaia.Core.Audio;
using Samaia.Core.Ipc;
using Samaia.Core.Library;
using Samaia.Core.Persistence;
using Samaia.Core.Playback;
using Samaia.Infrastructure.Database;
using Samaia.Infrastructure.Library;
using Samaia.Infrastructure.Metadata;
using Samaia.Infrastructure.Persistence;
using Samaia.Platform.Windows.IPC;
using Serilog;

namespace Samaia.App;

public partial class App : Application
{
    SingleInstance? _instance;
    ServiceProvider? _services;
    MainViewModel? _vm;
    Samaia.App.Floating.WindowManager? _windows;
    Samaia.App.Shell.ShellIntegration? _shell;
    DateTime _lastOpenUtc;
    List<IpcMessage>? _pendingMessages = [];
    bool _shuttingDown;

    static string DataDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Samaia");

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ConfigureLogging();
        Loc.Apply(Samaia.Core.Models.AppLanguage.Arabic); // replaced by the saved language once settings load
        Samaia.App.Theming.ThemeManager.Apply(Samaia.Core.Models.AppTheme.Dark); // replaced by the saved theme once settings load

        // Run by the uninstaller: remove this exe's "Open with" registrations, then exit (no window, no single-instance hand-off).
        if (e.Args is ["--unregister"])
        {
            try { Samaia.Platform.Windows.Shell.FileAssociations.ForCurrentUser().Unregister(Environment.ProcessPath ?? "", MainViewModel.RegisteredExtensions); }
            catch (Exception ex) { Log.Warning(ex, "Unregistering file types failed"); }
            Shutdown();
            return;
        }

        var files = e.Args.Select(a => PathValidator.TryNormalizeAudioFile(ResolveArg(a), out var full) ? full : null).OfType<string>().ToList();

        _instance = new SingleInstance();
        if (!_instance.IsPrimary)
        {
            bool sent = false;
            foreach (var msg in IpcMessage.Batches(files)) // large drops need several messages
            {
                if (!await _instance.SendToPrimaryAsync(msg, TimeSpan.FromSeconds(5))) break;
                sent = true;
            }
            if (sent)
            {
                Log.Information("Handed {Count} file(s) to the running instance", files.Count);
                Shutdown();
                return;
            }
            Log.Warning("Running instance did not answer; starting a standalone window");
        }
        else
        {
            // Listen before the slow part of startup (database, window) so a second launch never times out and
            // opens its own window; messages wait in _pendingMessages until the session is loaded.
            _instance.StartServer(m => Dispatcher.BeginInvoke(() => OnInstanceMessage(m)));
        }

        try
        {
            var db = new SamaiaDatabase(SamaiaDatabase.DefaultPath());
            await Task.Run(db.Initialize); // migrations / integrity check stay off the UI thread
            if (db.QuarantinedPath is { } q) Log.Warning("Corrupt database moved aside to {Path}; started with a fresh one", q);
            _services = ConfigureServices(db);
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Startup failed");
            MessageBox.Show(Loc.Get("Err.StartupDb") + "\n" + ex.Message, Loc.Get("AppName"), MessageBoxButton.OK, MessageBoxImage.Error,
                MessageBoxResult.OK, Loc.Language == Samaia.Core.Models.AppLanguage.Arabic ? MessageBoxOptions.RtlReading : MessageBoxOptions.None);
            Shutdown(1);
            return;
        }

        MainWindow window;
        try
        {
            _vm = _services.GetRequiredService<MainViewModel>();
            window = new MainWindow(_vm);
            _windows = new Samaia.App.Floating.WindowManager(window, _vm);
        }
        catch (Exception ex)
        {
            // Without a window the process would linger invisibly: report and exit.
            Log.Fatal(ex, "Main window could not be created");
            MessageBox.Show(Loc.Get("Err.Unexpected") + "\n" + ex.Message, Loc.Get("AppName"), MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        MainWindow = window;
        window.Closing += OnMainWindowClosing;
        _vm.ExitForUpdateRequested += (_, _) => window.Close(); // full shutdown (session saved), so the installer can replace the files
        window.Show();
        _shell = new Samaia.App.Shell.ShellIntegration(window, _vm);

        try { await _vm.InitializeAsync(files); }
        catch (Exception ex) { Log.Error(ex, "Initial load failed"); }

        if (_pendingMessages is { } pending)
        {
            _pendingMessages = null;
            foreach (var m in pending) OnInstanceMessage(m);
        }
    }

    /// <summary>Shell arguments may be relative to the caller's directory; IPC itself only carries absolute paths.</summary>
    static string ResolveArg(string arg)
    {
        try { return Path.IsPathFullyQualified(arg) ? arg : Path.GetFullPath(arg); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return arg; }
    }

    void OnInstanceMessage(IpcMessage message)
    {
        if (_pendingMessages is not null) { _pendingMessages.Add(message); return; } // still starting up
        if (MainWindow is not MainWindow window) return;
        window.BringToFront();
        if (message.Command != IpcCommand.Open || _vm is null) return;
        // Explorer starts one process per selected file: the first one plays, the rest of the burst is queued after it.
        var now = DateTime.UtcNow;
        bool burst = now - _lastOpenUtc < TimeSpan.FromSeconds(1);
        _lastOpenUtc = now;
        _ = burst ? _vm.Player.OpenAsync(message.Paths, playNow: false) : _vm.OpenFilesAsync(message.Paths);
    }

    async void OnMainWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_shuttingDown || _vm is null) return;
        // Persist the session before the window goes away; a hung disk must not keep the app alive.
        e.Cancel = true;
        _shuttingDown = true;
        _windows?.SaveMainPlacement();
        try { await _vm.ShutdownAsync().WaitAsync(TimeSpan.FromSeconds(3)); }
        catch (Exception ex) { Log.Warning(ex, "Saving session on exit failed"); }
        _windows?.Dispose(); // hotkeys unregistered, floating windows closed
        _shell?.Dispose();   // tray icon removed, media controls cleared
        try { await ((MainWindow)sender!).PlayExitAnimationAsync(); }
        catch (Exception ex) { Log.Debug(ex, "Exit animation skipped"); }
        ((Window)sender!).Close();
    }

    static ServiceProvider ConfigureServices(SamaiaDatabase db)
    {
        var s = new ServiceCollection();
        s.AddSingleton(db);
        s.AddSingleton<ILibraryRepository, SqliteLibraryRepository>();
        s.AddSingleton<IPlaybackRepository, SqlitePlaybackRepository>();
        s.AddSingleton<ISettingsRepository, SqliteSettingsRepository>();
        s.AddSingleton<IHistoryRepository, SqliteHistoryRepository>();
        s.AddSingleton<IBookmarkRepository, SqliteBookmarkRepository>();
        s.AddSingleton<IPlaylistRepository, SqlitePlaylistRepository>();
        s.AddSingleton<ILoudnessRepository, SqliteLoudnessRepository>();
        s.AddSingleton<IMetadataReader, TagLibMetadataReader>();
        s.AddSingleton<ILibraryScanner, LibraryScanner>();
        s.AddSingleton<IAudioDecoderFactory, AudioDecoderFactory>();
        s.AddSingleton<IAudioClipExporter, AudioClipExporter>();
        s.AddSingleton(sp => new LoudnessNormalizer(sp.GetRequiredService<IAudioDecoderFactory>(), sp.GetRequiredService<ILoudnessRepository>(), FileFingerprint.Compute));
        s.AddSingleton<Samaia.Audio.Abstractions.IAudioOutputFactory, WasapiAudioOutputFactory>();
        s.AddSingleton<IAudioPlaybackService>(sp => new PlaybackEngine(sp.GetRequiredService<IAudioDecoderFactory>(),
            sp.GetRequiredService<Samaia.Audio.Abstractions.IAudioOutputFactory>(), gains: sp.GetRequiredService<LoudnessNormalizer>()));
        s.AddSingleton<IAudioDeviceService, WasapiDeviceService>();
        s.AddSingleton(sp =>
        {
            var dispatcher = Current.Dispatcher;
            MainViewModel? vm = null;
            return new PlayerController(sp.GetRequiredService<IAudioPlaybackService>(), sp.GetRequiredService<IPlaybackRepository>(),
                FileFingerprint.Compute, a => dispatcher.BeginInvoke(a),
                () => (vm ??= sp.GetRequiredService<MainViewModel>()).Settings);
        });
        s.AddSingleton(sp => new MainServices(
            sp.GetRequiredService<IAudioPlaybackService>(), sp.GetRequiredService<IAudioDeviceService>(), sp.GetRequiredService<ILibraryRepository>(),
            sp.GetRequiredService<ILibraryScanner>(), sp.GetRequiredService<ISettingsRepository>(), sp.GetRequiredService<IHistoryRepository>(),
            sp.GetRequiredService<IBookmarkRepository>(), sp.GetRequiredService<IPlaylistRepository>(), sp.GetRequiredService<IMetadataReader>(),
            sp.GetRequiredService<IAudioClipExporter>(), sp.GetRequiredService<LoudnessNormalizer>(), sp.GetRequiredService<PlayerController>()));
        s.AddSingleton<MainViewModel>();
        return s.BuildServiceProvider();
    }

    static void ConfigureLogging()
    {
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.Async(a => a.File(Path.Combine(DataDirectory, "logs", "samaia-.log"),
                rollingInterval: RollingInterval.Day, retainedFileCountLimit: 7, fileSizeLimitBytes: 5 * 1024 * 1024, rollOnFileSizeLimit: true))
            .CreateLogger();
        Log.Information("Samaia {Version} starting on {OS}", typeof(App).Assembly.GetName().Version, Environment.OSVersion);

        Current.DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Fatal(e.ExceptionObject as Exception, "Unhandled exception");
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error(e.Exception, "Unobserved task exception"); e.SetObserved(); };
        if (Environment.GetEnvironmentVariable("SAMAIA_DIAG") == "1") StartDiagnostics();
    }

    static Timer? _diagTimer;

    /// <summary>Opt-in (SAMAIA_DIAG=1) allocation/GC trace for the performance protocol (spec 13.2); off by default.</summary>
    static void StartDiagnostics()
    {
        long lastBytes = GC.GetTotalAllocatedBytes();
        int last0 = GC.CollectionCount(0), last1 = GC.CollectionCount(1), last2 = GC.CollectionCount(2);
        _diagTimer = new Timer(_ =>
        {
            long bytes = GC.GetTotalAllocatedBytes();
            int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
            Log.Information("DIAG alloc {KB:F1} KB/10s gc0 {G0} gc1 {G1} gc2 {G2} heap {Heap:F1} MB",
                (bytes - lastBytes) / 1024.0, g0 - last0, g1 - last1, g2 - last2, GC.GetTotalMemory(false) / 1048576.0);
            (lastBytes, last0, last1, last2) = (bytes, g0, g1, g2);
        }, null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
    }

    static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error(e.Exception, "Unhandled UI exception");
        MessageBox.Show(Loc.Get("Err.Unexpected") + "\n" + e.Exception.Message, Loc.Get("AppName"),
            MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK, Loc.Language == Samaia.Core.Models.AppLanguage.Arabic ? MessageBoxOptions.RtlReading : MessageBoxOptions.None);
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _windows?.Dispose();
        _shell?.Dispose();
        _vm?.Dispose();
        _services?.Dispose(); // disposes the engine, device service
        _instance?.Dispose();
        Log.Information("Samaia exiting with code {Code}", e.ApplicationExitCode);
        Log.CloseAndFlush();
        base.OnExit(e);
    }
}
