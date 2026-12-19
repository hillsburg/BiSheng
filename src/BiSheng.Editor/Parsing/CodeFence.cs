namespace BiSheng.Editor.Parsing;

/// <summary>正文和大纲共享的代码围栏特征。默认值表示没有围栏。</summary>
public readonly record struct CodeFence
{
    private readonly char _marker;
    private readonly int _length;
    private readonly bool _hasInfo;

    private CodeFence(char marker, int length, bool hasInfo)
    {
        _marker = marker;
        _length = length;
        _hasInfo = hasInfo;
    }

    /// <summary>是否识别到了至少三个连续的反引号或波浪号。</summary>
    public bool IsPresent => _length > 0;

    /// <summary>识别候选围栏，反引号围栏的信息串不能再包含反引号。</summary>
    public static CodeFence Parse(ReadOnlySpan<char> line)
    {
        line = line.TrimStart();
        if (line.Length < 3 || line[0] is not ('`' or '~'))
        {
            return default;
        }

        int length = 1;
        while (length < line.Length && line[length] == line[0])
        {
            length++;
        }

        var info = line[length..].Trim();
        if (length < 3 || (line[0] == '`' && info.Contains('`')))
        {
            return default;
        }

        return new CodeFence(line[0], length, !info.IsEmpty);
    }

    /// <summary>仅同字符、长度足够且没有信息串的行能闭合围栏。返回当前行是否为实际边界。</summary>
    public bool TryAdvance(ref CodeFence open)
    {
        if (!IsPresent)
        {
            return false;
        }

        if (!open.IsPresent)
        {
            open = this;
            return true;
        }

        if (_marker != open._marker || _length < open._length || _hasInfo)
        {
            return false;
        }

        open = default;
        return true;
    }
}
