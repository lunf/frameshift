using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using FrameShift.Core;

namespace FrameShift;

internal sealed class Wallpaper(Action<string>? applyWallpaper = null) : IWallpaperTarget
{
    public void Apply(string imagePath, int width, int height)
    {
        var prepared = imagePath + ".prepared";
        try
        {
            using (var image = ReadImage(imagePath))
            using (var bitmap = new Bitmap(width, height))
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.CompositingQuality = CompositingQuality.HighQuality;
                graphics.Clear(Color.Black);
                var scale = Math.Max((double)width / image.Width, (double)height / image.Height);
                var w = (float)(image.Width * scale);
                var h = (float)(image.Height * scale);
                graphics.DrawImage(image, (width - w) / 2, (height - h) / 2, w, h);
                bitmap.Save(prepared, ImageFormat.Jpeg);
            }
            File.Move(prepared, imagePath, overwrite: true);
            if (applyWallpaper is not null) applyWallpaper(imagePath);
            else if (!SystemParametersInfo(0x0014, 0, imagePath, 0x01 | 0x02))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows could not set the desktop wallpaper.");
        }
        finally { if (File.Exists(prepared)) File.Delete(prepared); }
    }

    private static Image ReadImage(string path)
    {
        Image? image = null;
        try
        {
            image = Image.FromFile(path);
            ApplyOrientation(image);
            return image;
        }
        catch (Exception ex) when (ex is ArgumentException or OutOfMemoryException or ExternalException)
        {
            image?.Dispose();
            throw new PhotoSourceException("The selected photo could not be decoded as an image. Try another photo.");
        }
    }

    // Cameras and phones often store pixels unrotated and record the intended rotation in EXIF.
    private static void ApplyOrientation(Image image)
    {
        const int orientationTag = 0x0112;
        if (!image.PropertyIdList.Contains(orientationTag)) return;
        if (image.GetPropertyItem(orientationTag)?.Value is not { Length: >= 2 } value) return;
        var rotation = BitConverter.ToUInt16(value, 0) switch
        {
            2 => RotateFlipType.RotateNoneFlipX,
            3 => RotateFlipType.Rotate180FlipNone,
            4 => RotateFlipType.Rotate180FlipX,
            5 => RotateFlipType.Rotate90FlipX,
            6 => RotateFlipType.Rotate90FlipNone,
            7 => RotateFlipType.Rotate270FlipX,
            8 => RotateFlipType.Rotate270FlipNone,
            _ => RotateFlipType.RotateNoneFlipNone
        };
        if (rotation != RotateFlipType.RotateNoneFlipNone) image.RotateFlip(rotation);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint param, string value, uint flags);
}
