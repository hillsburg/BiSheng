using System.IO;
using System.Net.Http;
using System.Windows.Media.Imaging;

namespace BiSheng.Editor.Rendering;

/// <summary>在后台读取并解码本地和网络预览。冻结后才允许界面线程使用，原始文件保持不变。</summary>
internal static class ImagePreviewLoader
{
    // 限制解码并发，避免快速滚动时多个大图同时占用大量临时内存。
    private static readonly SemaphoreSlim DecodeSlots = new(2);
    private static readonly SemaphoreSlim DownloadSlots = new(3);
    private static readonly HttpClient Client = new()
    {
        Timeout = TimeSpan.FromSeconds(10),
        MaxResponseContentBufferSize = 32 * 1024 * 1024
    };

    /// <summary>网络等待不占用解码槽位。本地打开文件和 WPF 解码均在后台执行。</summary>
    internal static async Task<BitmapSource> LoadAsync(string path, int targetWidth, CancellationToken token)
    {
        if (!path.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            return await DecodeAsync(() => File.OpenRead(path), targetWidth, token).ConfigureAwait(false);
        }

        // 直到解码结束才释放下载名额，避免大量已下载的字节数组排队等待解码。
        await DownloadSlots.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var bytes = await Client.GetByteArrayAsync(path, token).ConfigureAwait(false);
            return await DecodeAsync(() => new MemoryStream(bytes, writable: false), targetWidth, token)
                .ConfigureAwait(false);
        }
        finally
        {
            DownloadSlots.Release();
        }
    }

    /// <summary>仅在获得解码名额后打开输入流，排队时可以响应笔记切换的取消信号。</summary>
    private static async Task<BitmapSource> DecodeAsync(Func<Stream> open, int targetWidth, CancellationToken token)
    {
        await DecodeSlots.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                using var stream = open();
                return Decode(stream, targetWidth);
            }, token).ConfigureAwait(false);
        }
        finally
        {
            DecodeSlots.Release();
        }
    }

    /// <summary>先读尺寸再指定解码宽度，避免放大小图。对极高的长图同时限制高度和总像素数。</summary>
    internal static BitmapSource Decode(Stream stream, int targetWidth)
    {
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
        int width = frame.PixelWidth;
        int height = frame.PixelHeight;
        const int pixelLimit = 4 * 1024 * 1024;
        double scale = Math.Min(Math.Min((double)targetWidth / width, 8192.0 / height),
            Math.Sqrt(pixelLimit / ((double)width * height)));

        stream.Position = 0;
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        if (scale < 1)
        {
            bitmap.DecodePixelWidth = Math.Max(1, (int)(width * scale));
            bitmap.DecodePixelHeight = Math.Max(1, (int)(height * scale));
        }

        bitmap.EndInit();
        // BitmapImage.StreamSource 会保留网络响应的整个字节数组。复制最终像素后即可回收压缩数据。
        if (stream is MemoryStream)
        {
            var detached = new WriteableBitmap(bitmap);
            detached.Freeze();
            return detached;
        }

        bitmap.Freeze();
        return bitmap;
    }
}
