using System.Drawing.Imaging;
using FrameShift;
using FrameShift.Core;

namespace FrameShift.Windows.Tests;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--read-test-credential")
        {
            if (!args[1].StartsWith("FrameShift.Tests.ApiKey.", StringComparison.Ordinal)) return 2;
            return new WindowsAccessKeyStore(args[1]).Load() == "test-only-not-a-real-api-key" ? 0 : 1;
        }
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (args.Contains("--preview"))
        {
            using var dialog = new InputDialog("Unsplash API setup",
                TrayApp.ApiSetupDescription, "", secret: true);
            dialog.ShowDialog();
            return 0;
        }
        var root = Path.Combine(Path.GetTempPath(), "FrameShift.Windows.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            CheckStartupCommands(root);
            CheckAccessKeyPersistence();
            using (var indicator = new LoadingIndicator(new Size(32, 32)))
            {
                if (indicator.Frames.Length != 12) throw new Exception("Loading animation frames are missing.");
                using var sheet = new Bitmap(384, 64);
                using var canvas = Graphics.FromImage(sheet);
                canvas.Clear(Color.White);
                canvas.FillRectangle(Brushes.Black, 0, 32, 384, 32);
                for (var i = 0; i < indicator.Frames.Length; i++)
                {
                    using var bitmap = indicator.Frames[i].ToBitmap();
                    canvas.DrawImage(bitmap, i * 32, 0);
                    canvas.DrawImage(bitmap, i * 32, 32);
                }
                if (args.Length == 2 && args[0] == "--loading-sheet") sheet.Save(args[1], ImageFormat.Png);
            }
            Console.WriteLine("PASS loading animation frames render after native handles are released");
            var path = Path.Combine(root, "wallpaper.jpg");
            using (var source = new Bitmap(100, 200))
            {
                using var graphics = Graphics.FromImage(source);
                graphics.Clear(Color.Red);
                graphics.FillRectangle(Brushes.Blue, 0, 75, 100, 50);
                source.Save(path, ImageFormat.Png);
            }
            new Wallpaper().Prepare(path, 160, 90);
            using (var image = new Bitmap(path))
            {
                if (image.Width != 160 || image.Height != 90 || image.RawFormat.Guid != ImageFormat.Jpeg.Guid)
                    throw new Exception("Image dimensions or encoding are incorrect.");
                if (image.GetPixel(80, 45).B < 200) throw new Exception("Image was not center-cropped.");
            }
            if (Directory.GetFiles(root).Length != 1) throw new Exception("Image preparation did not clean up.");
            Console.WriteLine("PASS native image decoding, JPEG conversion, display sizing, and center crop");

            CheckPhotoOrientation(root);

            File.WriteAllText(path, "invalid image");
            var rejected = false;
            try { new Wallpaper().Prepare(path, 160, 90); }
            catch (PhotoSourceException) { rejected = true; }
            if (!rejected) throw new Exception("Invalid image was accepted.");
            Console.WriteLine("PASS invalid images are rejected before the wallpaper changes");

            CheckMonitors();
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static void CheckMonitors()
    {
        // Only reads the monitor list; setting a wallpaper here would change the real desktop.
        var displays = MonitorWallpaper.GetDisplays();
        if (displays.Count == 0)
        {
            Console.WriteLine("SKIP monitor list: Windows did not report any monitors in this session");
            return;
        }
        var expected = Screen.AllScreens.Select(s => (s.Bounds.Width, s.Bounds.Height)).Order();
        if (!displays.Select(d => (d.Width, d.Height)).Order().SequenceEqual(expected) || displays.Any(d => string.IsNullOrEmpty(d.Id)))
            throw new Exception("The monitor list does not match the connected screens.");
        Console.WriteLine($"PASS Windows lists {displays.Count} monitor(s) with the same sizes as the connected screens");
    }

    private static void CheckPhotoOrientation(string root)
    {
        // Stored corners, clockwise from top left, and where each EXIF orientation should display them.
        var stored = new[] { Color.Red, Color.Lime, Color.Blue, Color.White };
        var expected = new Dictionary<ushort, int[]>
        {
            [1] = [0, 1, 2, 3], [2] = [1, 0, 3, 2], [3] = [2, 3, 0, 1], [4] = [3, 2, 1, 0],
            [5] = [0, 3, 2, 1], [6] = [3, 0, 1, 2], [7] = [2, 1, 0, 3], [8] = [1, 2, 3, 0]
        };
        foreach (var (orientation, corners) in expected)
        {
            var path = Path.Combine(root, "oriented.jpg");
            using (var source = new Bitmap(160, 80))
            {
                using (var graphics = Graphics.FromImage(source))
                {
                    var points = new[] { new Point(0, 0), new Point(80, 0), new Point(80, 40), new Point(0, 40) };
                    for (var i = 0; i < points.Length; i++)
                    {
                        using var brush = new SolidBrush(stored[i]);
                        graphics.FillRectangle(brush, new Rectangle(points[i], new Size(80, 40)));
                    }
                }
                using var encoded = new MemoryStream();
                source.Save(encoded, ImageFormat.Jpeg);
                File.WriteAllBytes(path, AddOrientation(encoded.ToArray(), orientation));
            }
            using (var check = Image.FromFile(path))
                if (!check.PropertyIdList.Contains(0x0112)) throw new Exception("The test photo has no orientation tag.");
            var (width, height) = orientation >= 5 ? (80, 160) : (160, 80);
            new Wallpaper().Prepare(path, width, height);
            using (var image = new Bitmap(path))
            {
                var samples = new[] { image.GetPixel(width / 4, height / 4), image.GetPixel(width * 3 / 4, height / 4),
                    image.GetPixel(width * 3 / 4, height * 3 / 4), image.GetPixel(width / 4, height * 3 / 4) };
                for (var i = 0; i < samples.Length; i++)
                {
                    var want = stored[corners[i]];
                    if (Math.Abs(samples[i].R - want.R) > 40 || Math.Abs(samples[i].G - want.G) > 40 || Math.Abs(samples[i].B - want.B) > 40)
                        throw new Exception($"EXIF orientation {orientation} was not applied correctly.");
                }
            }
            File.Delete(path);
        }
        Console.WriteLine("PASS all eight EXIF orientations display upright");
    }

    private static byte[] AddOrientation(byte[] jpeg, ushort orientation)
    {
        // A minimal little-endian EXIF segment holding only the orientation, placed after any JFIF header.
        byte[] exif = [0xFF, 0xE1, 0, 34, .. "Exif\0\0"u8, .. "II"u8, 42, 0, 8, 0, 0, 0, 1, 0,
            0x12, 0x01, 3, 0, 1, 0, 0, 0, (byte)orientation, 0, 0, 0, 0, 0, 0, 0];
        var position = jpeg[2] == 0xFF && jpeg[3] == 0xE0 ? 4 + (jpeg[4] << 8 | jpeg[5]) : 2;
        return [.. jpeg[..position], .. exif, .. jpeg[position..]];
    }

    private static void CheckAccessKeyPersistence()
    {
        var target = "FrameShift.Tests.ApiKey." + Guid.NewGuid().ToString("N");
        var store = new WindowsAccessKeyStore(target);
        try
        {
            if (store.Load() is not null) throw new Exception("Temporary credential already exists.");
            store.Save("test-only-not-a-real-api-key");
            var executable = Environment.ProcessPath ?? throw new Exception("Could not locate the test executable.");
            var start = new System.Diagnostics.ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                start.ArgumentList.Add(typeof(Program).Assembly.Location);
            start.ArgumentList.Add("--read-test-credential");
            start.ArgumentList.Add(target);
            using var child = System.Diagnostics.Process.Start(start) ?? throw new Exception("Could not start persistence check.");
            if (!child.WaitForExit(10000)) { child.Kill(); throw new Exception("Persistence check timed out."); }
            if (child.ExitCode != 0) throw new Exception("Saved key was not readable in a separate process.");
            new WindowsAccessKeyStore(target).Save("updated-test-only-key");
            if (new WindowsAccessKeyStore(target).Load() != "updated-test-only-key")
                throw new Exception("Updated key was not persisted.");
        }
        finally { store.Delete(); }
        if (store.Load() is not null) throw new Exception("Temporary credential was not cleaned up.");
        Console.WriteLine("PASS Windows Credential Manager restores keys in a separate process, updates them, and cleans up the test credential");
    }

    private static void CheckStartupCommands(string root)
    {
        foreach (var workingDirectory in new[] { @"D:\github\frame shift", @"D:\" })
        {
            var command = Autostart.BuildCommand(@"D:\My Apps\FrameShift.exe", workingDirectory);
            var pointer = CommandLineToArgvW(command, out var count);
            if (pointer == IntPtr.Zero) throw new Exception("Windows could not parse startup command.");
            try
            {
                var values = Enumerable.Range(0, count).Select(i => System.Runtime.InteropServices.Marshal.PtrToStringUni(
                    System.Runtime.InteropServices.Marshal.ReadIntPtr(pointer, i * IntPtr.Size))).ToArray();
                if (!values.SequenceEqual(new[] { @"D:\My Apps\FrameShift.exe", "--working-directory", workingDirectory }))
                    throw new Exception("Startup command did not preserve paths with spaces or trailing slashes.");
            }
            finally { LocalFree(pointer); }
        }
        var original = Environment.CurrentDirectory;
        try
        {
            Autostart.RestoreWorkingDirectory(["--working-directory", root]);
            if (Environment.CurrentDirectory != root) throw new Exception("Startup working directory was not restored.");
        }
        finally { Directory.SetCurrentDirectory(original); }
        Console.WriteLine("PASS Windows startup command quoting and working-directory restoration without changing the registry");
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CommandLineToArgvW(string commandLine, out int count);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
