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

    /// <summary>带信息串的起始围栏需要允许逐字编辑语言名。</summary>
    internal bool HasInfo => _hasInfo;

    /// <summary>补全结束围栏时保留起始行的符号及长度，语言名只留在开始行。</summary>
    internal string ClosingMarker => new string(_marker, _length);

    /// <summary>从原始行提取信息串首词，忽略附加参数，避免为过长的非语言标记分配字符串。</summary>
    internal string? GetLanguage(string text)
    {
        if (!HasInfo)
        {
            return null;
        }

        var info = text.AsSpan().TrimStart()[_length..].TrimStart();
        int length = 0;
        while (length < info.Length && !char.IsWhiteSpace(info[length]))
        {
            length++;
        }

        return length is > 0 and <= 32 ? info[..length].ToString().ToLowerInvariant() : null;
    }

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
