using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class PetImage
{
    public static BitmapSource Load(string path, bool removeBackground)
    {
        if (new FileInfo(path).Length > 50 * 1024 * 1024)
            throw new IOException("图片须小于 50 MB。");
        using (FileStream stream = File.OpenRead(path))
        {
            BitmapFrame frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation,
                BitmapCacheOption.None).Frames[0];
            int width = frame.PixelWidth, height = frame.PixelHeight;
            if (width < 1 || height < 1 || (long)width * height > 64000000)
                throw new IOException("图片尺寸超出支持范围。");
            BitmapMetadata metadata = frame.Metadata as BitmapMetadata;
            object orientation = null;
            try { if (metadata != null) orientation = metadata.GetQuery("/app1/ifd/{ushort=274}"); }
            catch (NotSupportedException) { }

            stream.Position = 0;
            BitmapImage image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = stream;
            image.CacheOption = BitmapCacheOption.OnLoad;
            if (Math.Max(width, height) > 900)
            {
                if (width >= height) image.DecodePixelWidth = 900;
                else image.DecodePixelHeight = 900;
            }
            image.EndInit();
            BitmapSource result = image;
            switch (orientation is ushort ? (ushort)orientation : 1)
            {
                case 2: result = new TransformedBitmap(result, new ScaleTransform(-1, 1)); break;
                case 3: result = new TransformedBitmap(result, new RotateTransform(180)); break;
                case 4: result = new TransformedBitmap(result, new ScaleTransform(1, -1)); break;
                case 5: result = new TransformedBitmap(result, new MatrixTransform(0, 1, 1, 0, 0, 0)); break;
                case 6: result = new TransformedBitmap(result, new RotateTransform(90)); break;
                case 7: result = new TransformedBitmap(result, new MatrixTransform(0, -1, -1, 0, 0, 0)); break;
                case 8: result = new TransformedBitmap(result, new RotateTransform(270)); break;
            }
            result = Normalize(result, removeBackground);
            result.Freeze();
            return result;
        }
    }

    internal static BitmapSource Normalize(BitmapSource source, bool removeBackground)
    {
        BitmapSource image = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int width = image.PixelWidth, height = image.PixelHeight;
        byte[] pixels = new byte[width * height * 4];
        image.CopyPixels(pixels, width * 4, 0);
        if (removeBackground) TryRemoveBackground(pixels, width, height);
        int left = width, right = -1, top = height, bottom = -1;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                if (pixels[(y * width + x) * 4 + 3] < 8) continue;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
            }
        if (right < left) throw new IOException("图片没有可见内容。");
        BitmapSource bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32,
            null, pixels, width * 4);
        return new CroppedBitmap(bitmap, new System.Windows.Int32Rect(left, top, right - left + 1, bottom - top + 1));
    }

    private static bool Similar(byte[] pixels, int a, int b)
    {
        return Math.Abs(pixels[a] - pixels[b]) <= 32 &&
            Math.Abs(pixels[a + 1] - pixels[b + 1]) <= 32 &&
            Math.Abs(pixels[a + 2] - pixels[b + 2]) <= 32;
    }

    private static void TryRemoveBackground(byte[] pixels, int width, int height)
    {
        int count = width * height;
        for (int i = 3; i < pixels.Length; i += 4) if (pixels[i] != 255) return;
        if (!Similar(pixels, 0, (width - 1) * 4) ||
            !Similar(pixels, 0, (count - width) * 4) ||
            !Similar(pixels, 0, (count - 1) * 4)) return;

        int[] queue = new int[count];
        bool[] marked = new bool[count];
        int end = 0;
        Action<int> add = delegate(int index) {
            if (marked[index] || !Similar(pixels, 0, index * 4)) return;
            marked[index] = true;
            queue[end++] = index;
        };
        for (int x = 0; x < width; x++) { add(x); add(count - width + x); }
        for (int y = 0; y < height; y++) { add(y * width); add(y * width + width - 1); }
        for (int i = 0; i < end; i++)
        {
            int index = queue[i], x = index % width;
            if (x > 0) add(index - 1);
            if (x < width - 1) add(index + 1);
            if (index >= width) add(index - width);
            if (index < count - width) add(index + width);
        }
        if (end == 0 || end > count * 0.95) return;
        for (int i = 0; i < end; i++) pixels[queue[i] * 4 + 3] = 0;
    }

    public static void Save(string path, BitmapSource image)
    {
        PngBitmapEncoder encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using (Stream file = File.Create(path)) encoder.Save(file);
    }
}
