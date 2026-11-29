namespace BiSheng.Client.Core.Platform;

/// <summary>
/// 敏感凭据（API Key）落盘加密抽象：Windows 使用 DPAPI，移动端使用系统 Keystore。
/// 安全约束：加密失败必须抛出异常，调用方据此拒绝明文写盘，禁止实现方静默回退为明文。
/// </summary>
public interface ISecretProtector
{
    /// <summary>加密方案名称，用于错误提示（如 “Windows DPAPI”）</summary>
    string DisplayName { get; }

    /// <summary>
    /// 加密明文，返回带方案前缀的可持久化字符串。
    /// </summary>
    /// <param name="plainText">非空明文</param>
    /// <exception cref="System.Security.Cryptography.CryptographicException">加密失败</exception>
    string Protect(string plainText);

    /// <summary>判断持久化值是否为本方案产出的密文（否则视为遗留明文）</summary>
    /// <param name="storedValue">配置文件中读取的原始值</param>
    bool IsProtected(string storedValue);

    /// <summary>
    /// 解密 <see cref="Protect"/> 产出的字符串。
    /// </summary>
    /// <param name="storedValue">带方案前缀的密文</param>
    /// <exception cref="System.Security.Cryptography.CryptographicException">解密失败（密钥丢失、跨用户等）</exception>
    string Unprotect(string storedValue);
}
