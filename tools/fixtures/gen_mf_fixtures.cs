// Produces Media Foundation-encoded fixtures (AAC/M4A, WMA) and an Arabic-tagged MP3.
// Run: dotnet run tools/fixtures/gen_mf_fixtures.cs -- tests/fixtures
#:property ManagePackageVersionsCentrally=false
#:property TargetFramework=net10.0-windows
#:package NAudio@3.3.0
#:package TagLibSharp@2.3.0
using NAudio.MediaFoundation;
using NAudio.Wave;

var dir = args[0];
var src = Path.Combine(dir, "tone_pcm16.wav");

MediaFoundationApi.Startup();
using (var r = new WaveFileReader(src)) MediaFoundationEncoder.EncodeToAac(r, Path.Combine(dir, "tone.m4a"), 128000);
using (var r = new WaveFileReader(src)) MediaFoundationEncoder.EncodeToWma(r, Path.Combine(dir, "tone.wma"), 128000);

// Arabic file name + Arabic tags (with diacritics) on a copy of the MP3 fixture.
var ar = Path.Combine(dir, "سورة الفاتحة.mp3");
File.Copy(Path.Combine(dir, "tone.mp3"), ar, overwrite: true);
using (var f = TagLib.File.Create(ar))
{
    f.Tag.Title = "سُورَةُ الفَاتِحَة";
    f.Tag.Performers = ["مشاري راشد العفاسي"];
    f.Tag.Album = "القرآن الكريم";
    f.Tag.Track = 1;
    f.Tag.Year = 2020;
    f.Save();
}
Console.WriteLine("done");
