namespace NetLens.Application.Dto;

/// <summary>解码器条目（内置可逆编解码；插件解码器未接入）。</summary>
public sealed record DecoderDto(string Id, string Name, string Description, bool CanEncode, bool CanDecode);

/// <summary>解码器测试台执行结果（<see cref="Encode"/> 为 <c>true</c> 表示编码方向）。</summary>
public sealed record DecoderResultDto(string DecoderId, bool Encode, string Output);
