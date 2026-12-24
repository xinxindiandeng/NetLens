namespace NetLens.Kernel.Models;

/// <summary>curl 脚本导出选项。</summary>
/// <param name="IncludeHeaders">是否输出 <c>-H</c> 请求头（Host / Content-Length 始终省略，交给 curl 自动生成）。</param>
/// <param name="IncludeBody">是否输出 <c>--data-raw</c> 请求体（二进制正文始终省略并加注释说明）。</param>
public sealed record CurlExportOptions(bool IncludeHeaders = true, bool IncludeBody = true);
