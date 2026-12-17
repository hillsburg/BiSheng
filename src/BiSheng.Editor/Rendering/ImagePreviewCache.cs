using System.Windows.Media.Imaging;

namespace BiSheng.Editor.Rendering;

/// <summary>每个编辑器独立的预览缓存。只在界面线程访问，同时限制条目数和估算的像素字节数。</summary>
internal sealed class ImagePreviewCache(long byteLimit = 64 * 1024 * 1024, int countLimit = 128)
{
    private readonly Dictionary<string, LinkedListNode<Entry>> _entries = new(StringComparer.Ordinal);
    private readonly LinkedList<Entry> _recent = new();
    private long _bytes;

    /// <summary>宽度按请求的像素档位记录，避免小原图在每次重绘时被误判为分辨率不足。</summary>
    private sealed record Entry(string Url, int Width, BitmapSource Bitmap, long Bytes);

    /// <summary>宽屏预览可以用于窄屏。命中时将对应节点移到队首。</summary>
    internal BitmapSource? Get(string url, int width)
    {
        if (!_entries.TryGetValue(url, out var node) || node.Value.Width < width)
        {
            return null;
        }

        _recent.Remove(node);
        _recent.AddFirst(node);
        return node.Value.Bitmap;
    }

    /// <summary>只缓存冻结的预览。按至少四字节每像素估算 WPF 显示成本，优先淘汰最久未访问的图片。</summary>
    internal void Put(string url, int width, BitmapSource bitmap)
    {
        long bytes = (long)bitmap.PixelWidth * bitmap.PixelHeight * Math.Max(4, (bitmap.Format.BitsPerPixel + 7) / 8);
        if (bytes > byteLimit || !bitmap.IsFrozen)
        {
            return;
        }

        Remove(url);
        _entries[url] = _recent.AddFirst(new Entry(url, width, bitmap, bytes));
        _bytes += bytes;
        while (_bytes > byteLimit || _entries.Count > countLimit)
        {
            Remove(_recent.Last!.Value.Url);
        }
    }

    /// <summary>同步服务写入新文件后，旧预览不再有效。</summary>
    internal void Remove(string url)
    {
        if (_entries.Remove(url, out var node))
        {
            _recent.Remove(node);
            _bytes -= node.Value.Bytes;
        }
    }
}
