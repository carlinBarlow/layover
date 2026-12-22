#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false

// Renders the LayoverLogo drawing from Brand.xaml into a multi size .ico (PNG frames), so the app icon is made
// from the same vector art as the logo in the window. Run from the repo root:
//   dotnet run tools/make-icon.cs -- src/Layover.App/Themes/Brand.xaml src/Layover.App/Assets/layover.ico [preview.png]

using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

if (args.Length < 2)
{
    Console.Error.WriteLine("usage: make-icon <Brand.xaml> <out.ico> [preview.png]");
    return 1;
}

// WPF rendering needs an STA thread
var exit = 0;
var thread = new Thread(() =>
{
    try { exit = Make(args); }
    catch (Exception ex) { Console.Error.WriteLine(ex); exit = 1; }
});
thread.SetApartmentState(ApartmentState.STA);
thread.Start();
thread.Join();
return exit;

static int Make(string[] args)
{
    ResourceDictionary brand;
    using (var xaml = File.OpenRead(args[0])) brand = (ResourceDictionary)XamlReader.Load(xaml);
    var logo = (DrawingImage)brand["LayoverLogo"];

    // The sizes Windows asks for: title bar and taskbar at 100 to 250% scale, Explorer views, Start
    int[] sizes = [16, 20, 24, 32, 40, 48, 64, 256];
    var frames = sizes.Select(size => (Size: size, Png: Render(logo, size))).ToList();

    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
    using (var ico = new BinaryWriter(File.Create(args[1])))
    {
        // ICONDIR, then one ICONDIRENTRY per frame, then the PNG data
        ico.Write((short)0); ico.Write((short)1); ico.Write((short)frames.Count);
        var offset = 6 + 16 * frames.Count;
        foreach (var (size, png) in frames)
        {
            ico.Write((byte)(size >= 256 ? 0 : size));   // 0 means 256
            ico.Write((byte)(size >= 256 ? 0 : size));
            ico.Write((byte)0);       // no palette
            ico.Write((byte)0);       // reserved
            ico.Write((short)1);      // colour planes
            ico.Write((short)32);     // bits per pixel
            ico.Write(png.Length);
            ico.Write(offset);
            offset += png.Length;
        }
        foreach (var (_, png) in frames) ico.Write(png);
    }
    Console.WriteLine($"Wrote {args[1]} ({string.Join(", ", sizes)} px)");

    if (args.Length > 2) File.WriteAllBytes(args[2], frames[^1].Png);
    return 0;
}

static byte[] Render(DrawingImage image, int size)
{
    var visual = new DrawingVisual();
    using (var dc = visual.RenderOpen()) dc.DrawImage(image, new Rect(0, 0, size, size));
    var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
    bitmap.Render(visual);

    var encoder = new PngBitmapEncoder();
    encoder.Frames.Add(BitmapFrame.Create(bitmap));
    using var stream = new MemoryStream();
    encoder.Save(stream);
    return stream.ToArray();
}
