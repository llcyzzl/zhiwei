using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Zhiwei.Native.Interop;

namespace Zhiwei.Native.Security;

/// <summary>
/// 凭据管理器操作失败（非“条目不存在”）。错误码不携带 Secret 内容。
/// </summary>
public sealed class CredentialManagerException : Exception
{
    public CredentialManagerException(string message, int win32Error)
        : base(message)
    {
        Win32Error = win32Error;
    }

    /// <summary>Win32 错误码（调用方用于日志脱敏后的诊断）。</summary>
    public int Win32Error { get; }
}

/// <summary>
/// Windows 凭据管理器（advapi32 CredRead/CredWrite/CredDelete）的最小封装。
/// 架构红线：本文件是本仓库唯一允许调用凭据管理器 API 的位置，App/Core 通过
/// <c>ISecretStore</c> 使用。Secret 只以 UTF-16 字节放入 CredentialBlob，
/// 不写入文件、不打印、不缓存到托管堆之外。
/// </summary>
public sealed class CredentialManagerStore
{
    /// <summary>当前平台是否支持凭据管理器（仅 Windows）。</summary>
    public static bool IsSupported => OperatingSystem.IsWindows();

    /// <summary>读取条目；不存在时返回 null。其它失败抛 <see cref="CredentialManagerException"/>。</summary>
    public string? Read(string targetName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetName);

        if (!NativeMethods.CredReadW(targetName, NativeMethods.CredTypeGeneric, 0, out var credentialPtr))
        {
            var error = Marshal.GetLastWin32Error();
            if (error == NativeMethods.ErrorNotFound)
            {
                return null;
            }

            throw new CredentialManagerException("读取凭据失败。", error);
        }

        try
        {
            var credential = Marshal.PtrToStructure<CREDENTIAL>(credentialPtr);
            return DecodeBlob(credential.CredentialBlob, credential.CredentialBlobSize);
        }
        finally
        {
            NativeMethods.CredFree(credentialPtr);
        }
    }

    /// <summary>写入（覆盖）条目。空值不允许写入，直接抛 <see cref="ArgumentException"/>。</summary>
    public void Write(string targetName, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetName);
        ArgumentException.ThrowIfNullOrEmpty(value);

        var bytes = Encoding.Unicode.GetBytes(value);
        var blob = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);

            var credential = new CREDENTIAL
            {
                Type = NativeMethods.CredTypeGeneric,
                TargetName = Marshal.StringToCoTaskMemUni(targetName),
                CredentialBlobSize = (uint)bytes.Length,
                CredentialBlob = blob,
                Persist = NativeMethods.CredPersistLocalMachine,
            };

            try
            {
                if (!NativeMethods.CredWriteW(ref credential, 0))
                {
                    throw new CredentialManagerException("写入凭据失败。", Marshal.GetLastWin32Error());
                }
            }
            finally
            {
                Marshal.FreeCoTaskMem(credential.TargetName);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            Marshal.FreeHGlobal(blob);
        }
    }

    /// <summary>删除条目；条目本来不存在也视为成功。</summary>
    public bool Delete(string targetName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetName);

        if (NativeMethods.CredDeleteW(targetName, NativeMethods.CredTypeGeneric, 0))
        {
            return true;
        }

        var error = Marshal.GetLastWin32Error();
        if (error == NativeMethods.ErrorNotFound)
        {
            return true;
        }

        throw new CredentialManagerException("删除凭据失败。", error);
    }

    /// <summary>
    /// 解码 CredentialBlob。正常写入（含 cmdkey）是 UTF-16LE；极少数第三方工具写 UTF-8，
    /// 因此先按 UTF-16 解，出现控制字符再回退 UTF-8；仍不可读则按不可用处理。
    /// </summary>
    private static string DecodeBlob(nint blob, uint size)
    {
        if (size == 0 || blob == 0)
        {
            return string.Empty;
        }

        var bytes = new byte[size];
        Marshal.Copy(blob, bytes, 0, (int)size);
        try
        {
            var unicode = Encoding.Unicode.GetString(bytes).TrimEnd('\0');
            if (!HasControlCharacters(unicode))
            {
                return unicode;
            }

            var utf8 = Encoding.UTF8.GetString(bytes).TrimEnd('\0');
            return HasControlCharacters(utf8) ? string.Empty : utf8;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private static bool HasControlCharacters(string text)
    {
        foreach (var ch in text)
        {
            if (ch < ' ' && ch != '\r' && ch != '\n' && ch != '\t')
            {
                return true;
            }
        }

        return false;
    }
}
