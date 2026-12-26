namespace NetLens.Application.Dto;

using NetLens.Kernel.Contracts;

/// <summary>插件权限位 DTO（默认全关；与 <see cref="PluginPermissions"/> 一一对应）。</summary>
public sealed record PluginPermissionsDto(
    bool ReadPackets = false,
    bool ReadDecryptedPayload = false,
    bool WritePacketFormats = false,
    bool WriteNotes = false,
    bool ProposeModification = false,
    bool RegisterAnalyzer = false,
    bool RegisterFilterField = false,
    bool RegisterKnowledge = false,
    bool RegisterUiPanel = false,
    bool NetworkAccess = false,
    bool FileSandbox = false)
{
    /// <summary>转为内核权限位。</summary>
    public PluginPermissions ToModel() =>
        new(ReadPackets, ReadDecryptedPayload, WritePacketFormats, WriteNotes, ProposeModification, RegisterAnalyzer, RegisterFilterField, RegisterKnowledge, RegisterUiPanel, NetworkAccess, FileSandbox);

    /// <summary>由内核权限位构造 DTO。</summary>
    /// <param name="permissions">内核权限位。</param>
    public static PluginPermissionsDto FromModel(PluginPermissions permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        return new(
            permissions.ReadPackets,
            permissions.ReadDecryptedPayload,
            permissions.WritePacketFormats,
            permissions.WriteNotes,
            permissions.ProposeModification,
            permissions.RegisterAnalyzer,
            permissions.RegisterFilterField,
            permissions.RegisterKnowledge,
            permissions.RegisterUiPanel,
            permissions.NetworkAccess,
            permissions.FileSandbox);
    }
}

/// <summary>插件信息 DTO（列表与操作结果用）。</summary>
/// <param name="Id">插件标识。</param>
/// <param name="Name">名称。</param>
/// <param name="Version">版本。</param>
/// <param name="Kind">形态：<c>declarative</c> / <c>dotnet</c> / <c>processisolated</c>。</param>
/// <param name="State">状态：<c>discovered</c> / <c>pendingpermission</c> / <c>loaded</c> / <c>disabled</c> / <c>failed</c> / <c>incompatible</c> / <c>unloaded</c>。</param>
/// <param name="Capabilities">声明能力。</param>
/// <param name="GrantedPermissions">当前已授予权限位。</param>
/// <param name="FailureCount">连续失败次数。</param>
/// <param name="LastError">最近失败原因（可空）。</param>
public sealed record PluginInfoDto(
    string Id,
    string Name,
    string Version,
    string Kind,
    string State,
    IReadOnlyList<string> Capabilities,
    PluginPermissionsDto GrantedPermissions,
    int FailureCount,
    string? LastError);
