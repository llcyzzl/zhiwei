using Zhiwei.Core.Contracts;
using Zhiwei.Native.Security;

namespace Zhiwei.App.Services;

/// <summary>
/// 把 Windows 凭据管理器（Native）适配成 Core 的 <see cref="ISecretStore"/>。
/// Core 只认逻辑名（例如 <c>zhihu_access_secret</c>），落盘时统一加 <c>zhiwei/</c> 前缀，
/// 与交接文档约定的条目 <c>zhiwei/zhihu_access_secret</c> 对齐（docs/02 §5：Secret 只进 Credential Manager）。
/// </summary>
public sealed class CredentialSecretStore : ISecretStore
{
    /// <summary>凭据目标名前缀。</summary>
    public const string TargetPrefix = "zhiwei/";

    private readonly CredentialManagerStore _store;

    /// <summary>创建适配器。</summary>
    public CredentialSecretStore(CredentialManagerStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <summary>当前设备是否支持凭据管理器（非 Windows 或 API 不可用时为 false）。</summary>
    public bool IsSupported => CredentialManagerStore.IsSupported;

    /// <summary>逻辑名转凭据目标名：Core 已经给出全名（如 <c>zhiwei/zhihu_access_secret</c>）时原样使用。</summary>
    public static string ToTargetName(string name) =>
        name.StartsWith(TargetPrefix, StringComparison.Ordinal) ? name : TargetPrefix + name;

    /// <inheritdoc />
    public Task<string?> GetAsync(string name, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_store.Read(ToTargetName(name)));
    }

    /// <inheritdoc />
    public Task SetAsync(string name, string value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _store.Write(ToTargetName(name), value);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task DeleteAsync(string name, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _store.Delete(ToTargetName(name));
        return Task.CompletedTask;
    }
}
