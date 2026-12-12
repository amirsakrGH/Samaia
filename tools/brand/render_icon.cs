// Renders the vector brand mark (src/Samaia.App/Assets/Brand/Logo.xaml) into a multi-resolution Samaia.ico + preview PNG.
// Run from the repo root: dotnet run tools/brand/render_icon.cs -- src/Samaia.App/Assets/Brand
#:property ManagePackageVersionsCentrally=false
#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property OutputType=Exe
#:property PublishAot=false
#:property PublishTrimmed=false
using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

var dir = Path.GetFullPath(args[0]);
Exception? error = null;
var t = new Thread(() =>
{
    try
    {
        ResourceDictionary dict;
        using (var fs = File.OpenRead(Path.Combine(dir, "Logo.xaml"))) dict = (ResourceDictionary)XamlReader.Load(fs);
        var big = (DrawingImage)dict["Logo.Icon"];
        var small = (DrawingImage)dict["Logo.IconSmall"];
        int[] sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
        var pngs = sizes.Select(s => Png(s <= 24 ? small : big, s)).ToList();
        File.WriteAllBytes(Path.Combine(dir, "Samaia.png"), Png(big, 512));
        using var ico = new BinaryWriter(File.Create(Path.Combine(dir, "Samaia.ico")));
        ico.Write((short)0); ico.Write((short)1); ico.Write((short)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            ico.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); ico.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            ico.Write((byte)0); ico.Write((byte)0); ico.Write((short)1); ico.Write((short)32);
            ico.Write(pngs[i].Length); ico.Write(offset);
            offset += pngs[i].Length;
        }
        foreach (var p in pngs) ico.Write(p);
    }
    catch (Exception e) { error = e; }
});
t.SetApartmentState(ApartmentState.STA);
t.Start();
t.Join();
if (error is not null) { Console.Error.WriteLine(error); return 1; }
Console.WriteLine($"Wrote {Path.Combine(dir, "Samaia.ico")}");
return 0;

static byte[] Png(DrawingImage img, int size)
{
    var dv = new DrawingVisual();
    using (var dc = dv.RenderOpen()) dc.DrawImage(img, new Rect(0, 0, size, size));
    var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
    bmp.Render(dv);
    var enc = new PngBitmapEncoder();
    enc.Frames.Add(BitmapFrame.Create(bmp));
    using var ms = new MemoryStream();
    enc.Save(ms);
    return ms.ToArray();
}
