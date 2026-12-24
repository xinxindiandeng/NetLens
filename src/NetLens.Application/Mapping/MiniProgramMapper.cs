namespace NetLens.Application.Mapping;

using NetLens.Application.Dto;
using NetLens.Kernel.WeChat;

/// <summary>微信/小程序模型到 DTO 的集中映射（列表与导入共用，避免字段口径漂移）。</summary>
internal static class MiniProgramMapper
{
    /// <summary>包记录 → 列表 DTO（<see cref="MiniProgramPackageDto.Format"/> 为格式名，<see cref="MiniProgramPackageDto.DisplayName"/> 缺省回退为标识）。</summary>
    /// <param name="package">包记录。</param>
    public static MiniProgramPackageDto ToDto(MiniProgramPackage package) => new(
        package.Id,
        package.DisplayName ?? package.Id,
        package.SourcePath,
        package.Format.ToString(),
        package.Status,
        package.SizeBytes,
        package.FileCount,
        package.AppId,
        package.ErrorCode,
        package.ModifiedAt);
}
