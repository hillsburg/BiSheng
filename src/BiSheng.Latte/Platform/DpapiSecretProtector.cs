using System.Security.Cryptography;
using System.Text;
using BiSheng.Client.Core.Platform;

namespace BiSheng.Latte.Platform;

/// <summary>
/// Windows DPAPI（CurrentUser 作用域）凭据加密：密文仅当前 Windows 用户可解。
/// 持久化格式为 “dpapi:” + Base64，与历史 config.json 完全兼容。
/// </summary>
public sealed class DpapiSecretProtector : ISecretProtector
{
    /// <summary>密文前缀：区分 DPAPI 密文与遗留明文</summary>
    private const string Prefix = "dpapi:";

    /// <inheritdoc />
    public string DisplayName => "Windows DPAPI";

    /// <inheritdoc />
    public string Protect(string plainText)
    {
        var bytes = ProtectedData.Protect(
            Encoding.UTF8.GetBytes(plainText),
            optionalEntropy: null,
            scope: DataProtectionScope.CurrentUser);
        return Prefix + Convert.ToBase64String(bytes);
    }

    /// <inheritdoc />
    public bool IsProtected(string storedValue) =>
        storedValue.StartsWith(Prefix, StringComparison.Ordinal);

    /// <inheritdoc />
    public string Unprotect(string storedValue)
    {
        byte[] payload;
        try
        {
            payload = Convert.FromBase64String(storedValue[Prefix.Length..]);
        }
        catch (FormatException ex)
        {
            // 统一为 CryptographicException，符合 ISecretProtector 的失败约定
            throw new CryptographicException("DPAPI 密文不是有效的 Base64", ex);
        }

        var bytes = ProtectedData.Unprotect(payload, null, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(bytes);
    }
}
