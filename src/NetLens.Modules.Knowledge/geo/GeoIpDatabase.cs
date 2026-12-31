namespace NetLens.Modules.Knowledge.Geo;

using System.IO.Compression;
using System.Reflection;
using System.Text;

/// <summary>
/// 离线 IPv4 归属库（嵌入资源 <c>geo/iptoasn-country-ipv4.geo</c>，格式 NLG2，数据源
/// ip2region v4（Apache-2.0）：<c>国家|省份|城市|运营商|国家码</c>）：首次访问时一次性解压为只读区间表
/// （按起始地址升序，二分查找，查询零分配），并附两位国家码到中文名的映射。
/// 只读实例可跨线程并发查询；IPv6 与保留地址不在库内，查询返回 <c>false</c> 由调用方按未收录降级（NIC-3001）。
/// </summary>
public sealed class GeoIpDatabase
{
    /// <summary>嵌入资源名（与 csproj 的 EmbeddedResource 及工程根命名空间一致）。</summary>
    private const string ResourceName = "NetLens.Modules.Knowledge.geo.iptoasn-country-ipv4.geo";

    /// <summary>解压后最大字节数（防止损坏资源导致无界分配；NLG2 全量约 5.3 MB）。</summary>
    private const int MaxDecompressedBytes = 16 * 1024 * 1024;

    private static readonly Lazy<GeoIpDatabase> LazyShared = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly Dictionary<string, string> ZhCountryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["US"] = "美国", ["AU"] = "澳大利亚", ["JP"] = "日本", ["TH"] = "泰国", ["CN"] = "中国",
        ["IN"] = "印度", ["MY"] = "马来西亚", ["KR"] = "韩国", ["HK"] = "中国香港", ["TW"] = "中国台湾",
        ["PH"] = "菲律宾", ["VN"] = "越南", ["IE"] = "爱尔兰", ["PS"] = "巴勒斯坦", ["ES"] = "西班牙",
        ["FR"] = "法国", ["NL"] = "荷兰", ["IT"] = "意大利", ["RU"] = "俄罗斯", ["AE"] = "阿联酋",
        ["JO"] = "约旦", ["RO"] = "罗马尼亚", ["TR"] = "土耳其", ["AR"] = "阿根廷", ["DK"] = "丹麦",
        ["BR"] = "巴西", ["ZA"] = "南非", ["CA"] = "加拿大", ["IL"] = "以色列", ["VG"] = "英属维尔京群岛",
        ["CY"] = "塞浦路斯", ["GB"] = "英国", ["AM"] = "亚美尼亚", ["GE"] = "格鲁吉亚", ["LV"] = "拉脱维亚",
        ["KG"] = "吉尔吉斯斯坦", ["EE"] = "爱沙尼亚", ["FI"] = "芬兰", ["AT"] = "奥地利", ["LT"] = "立陶宛",
        ["SE"] = "瑞典", ["UA"] = "乌克兰", ["PK"] = "巴基斯坦", ["ID"] = "印度尼西亚", ["PL"] = "波兰",
        ["MD"] = "摩尔多瓦", ["CZ"] = "捷克", ["SG"] = "新加坡", ["KZ"] = "哈萨克斯坦", ["DE"] = "德国",
        ["NO"] = "挪威", ["BH"] = "巴林", ["SC"] = "塞舌尔", ["BG"] = "保加利亚", ["CH"] = "瑞士",
        ["LU"] = "卢森堡", ["PA"] = "巴拿马", ["OM"] = "阿曼", ["IR"] = "伊朗", ["BE"] = "比利时",
        ["UZ"] = "乌兹别克斯坦", ["SI"] = "斯洛文尼亚", ["SA"] = "沙特阿拉伯", ["CO"] = "哥伦比亚", ["MX"] = "墨西哥",
        ["PT"] = "葡萄牙", ["GR"] = "希腊", ["SY"] = "叙利亚", ["IQ"] = "伊拉克", ["LB"] = "黎巴嫩",
        ["SK"] = "斯洛伐克", ["RS"] = "塞尔维亚", ["IS"] = "冰岛", ["HU"] = "匈牙利", ["KH"] = "柬埔寨",
        ["MK"] = "北马其顿", ["LI"] = "列支敦士登", ["JE"] = "泽西岛", ["HR"] = "克罗地亚", ["BA"] = "波黑",
        ["AZ"] = "阿塞拜疆", ["BY"] = "白俄罗斯", ["RE"] = "留尼汪", ["LY"] = "利比亚", ["YE"] = "也门",
        ["MQ"] = "马提尼克", ["IM"] = "马恩岛", ["BZ"] = "伯利兹", ["QA"] = "卡塔尔", ["KN"] = "圣基茨和尼维斯",
        ["BD"] = "孟加拉国", ["KW"] = "科威特", ["DO"] = "多米尼加共和国", ["GP"] = "瓜德罗普", ["MO"] = "中国澳门",
        ["AL"] = "阿尔巴尼亚", ["MP"] = "北马里亚纳群岛", ["AS"] = "美属萨摩亚", ["CR"] = "哥斯达黎加", ["EC"] = "厄瓜多尔",
        ["PE"] = "秘鲁", ["CL"] = "智利", ["PR"] = "波多黎各", ["NZ"] = "新西兰", ["PG"] = "巴布亚新几内亚",
        ["TT"] = "特立尼达和多巴哥", ["AF"] = "阿富汗", ["GD"] = "格林纳达", ["AG"] = "安提瓜和巴布达", ["BL"] = "圣巴泰勒米",
        ["VI"] = "美属维尔京群岛", ["AQ"] = "南极洲", ["JM"] = "牙买加", ["VC"] = "圣文森特和格林纳丁斯", ["DM"] = "多米尼克",
        ["KY"] = "开曼群岛", ["BS"] = "巴哈马", ["UY"] = "乌拉圭", ["HN"] = "洪都拉斯", ["BB"] = "巴巴多斯",
        ["LC"] = "圣卢西亚", ["PY"] = "巴拉圭", ["GT"] = "危地马拉", ["NP"] = "尼泊尔", ["TK"] = "托克劳",
        ["MM"] = "缅甸", ["MV"] = "马尔代夫", ["FJ"] = "斐济", ["MN"] = "蒙古", ["WF"] = "瓦利斯和富图纳",
        ["SM"] = "圣马力诺", ["ME"] = "黑山", ["GI"] = "直布罗陀", ["BT"] = "不丹", ["GL"] = "格陵兰",
        ["MC"] = "摩纳哥", ["MT"] = "马耳他", ["TJ"] = "塔吉克斯坦", ["VE"] = "委内瑞拉", ["SV"] = "萨尔瓦多",
        ["LA"] = "老挝", ["CW"] = "库拉索", ["CV"] = "佛得角", ["SS"] = "南苏丹", ["PF"] = "法属波利尼西亚",
        ["BW"] = "博茨瓦纳", ["BO"] = "玻利维亚", ["HT"] = "海地", ["NG"] = "尼日利亚", ["CM"] = "喀麦隆",
        ["GU"] = "关岛", ["PW"] = "帕劳", ["CD"] = "刚果（金）", ["NI"] = "尼加拉瓜", ["EG"] = "埃及",
        ["ZW"] = "津巴布韦", ["LR"] = "利比里亚", ["KE"] = "肯尼亚", ["TZ"] = "坦桑尼亚", ["ZM"] = "赞比亚",
        ["RW"] = "卢旺达", ["TN"] = "突尼斯", ["MG"] = "马达加斯加", ["AO"] = "安哥拉", ["NA"] = "纳米比亚",
        ["CI"] = "科特迪瓦", ["GH"] = "加纳", ["MW"] = "马拉维", ["ML"] = "马里", ["BJ"] = "贝宁",
        ["UG"] = "乌干达", ["MZ"] = "莫桑比克", ["GM"] = "冈比亚", ["LS"] = "莱索托", ["MU"] = "毛里求斯",
        ["GN"] = "几内亚", ["SZ"] = "斯威士兰", ["BF"] = "布基纳法索", ["SO"] = "索马里", ["SL"] = "塞拉利昂",
        ["SD"] = "苏丹", ["NE"] = "尼日尔", ["CF"] = "中非共和国", ["TG"] = "多哥", ["BI"] = "布隆迪",
        ["GQ"] = "赤道几内亚", ["SN"] = "塞内加尔", ["MA"] = "摩洛哥", ["DZ"] = "阿尔及利亚", ["MR"] = "毛里塔尼亚",
        ["GA"] = "加蓬", ["DJ"] = "吉布提", ["YT"] = "马约特", ["TD"] = "乍得", ["AP"] = "亚太地区",
        ["LK"] = "斯里兰卡", ["NC"] = "新喀里多尼亚", ["NR"] = "瑙鲁", ["TL"] = "东帝汶", ["FM"] = "密克罗尼西亚联邦",
        ["TO"] = "汤加", ["SB"] = "所罗门群岛", ["MF"] = "法属圣马丁", ["SR"] = "苏里南", ["AI"] = "安圭拉",
        ["MH"] = "马绍尔群岛", ["VU"] = "瓦努阿图", ["GG"] = "根西岛", ["AD"] = "安道尔", ["FO"] = "法罗群岛",
        ["NU"] = "纽埃", ["BN"] = "文莱", ["BM"] = "百慕大", ["SX"] = "荷属圣马丁", ["TC"] = "特克斯和凯科斯群岛",
        ["PM"] = "圣皮埃尔和密克隆", ["FK"] = "福克兰群岛", ["GS"] = "南乔治亚和南桑威奇群岛", ["TM"] = "土库曼斯坦", ["CG"] = "刚果（布）",
        ["ST"] = "圣多美和普林西比", ["ET"] = "埃塞俄比亚", ["KM"] = "科摩罗", ["GW"] = "几内亚比绍", ["NF"] = "诺福克岛",
        ["WS"] = "萨摩亚", ["KI"] = "基里巴斯", ["CK"] = "库克群岛", ["GF"] = "法属圭亚那", ["BQ"] = "加勒比荷兰",
        ["AW"] = "阿鲁巴", ["CU"] = "古巴", ["GY"] = "圭亚那", ["KP"] = "朝鲜", ["VA"] = "梵蒂冈",
        ["ER"] = "厄立特里亚", ["TV"] = "图瓦卢", ["IO"] = "英属印度洋领地", ["MS"] = "蒙特塞拉特", ["AX"] = "奥兰群岛",
        ["XK"] = "科索沃", ["SH"] = "圣赫勒拿", ["SJ"] = "斯瓦尔巴和扬马延", ["PN"] = "皮特凯恩群岛",
    };

    private readonly string[] _codeStrings;
    private readonly string[] _places;
    private readonly uint[] _starts;
    private readonly uint[] _ends;
    private readonly byte[] _codes;
    private readonly int[] _placeIndexes;

    private GeoIpDatabase(string[] codeStrings, string[] places, uint[] starts, uint[] ends, byte[] codes, int[] placeIndexes)
    {
        _codeStrings = codeStrings;
        _places = places;
        _starts = starts;
        _ends = ends;
        _codes = codes;
        _placeIndexes = placeIndexes;
    }

    /// <summary>共享只读实例（首次访问解压并构建区间表；可在启动阶段用 <see cref="WarmupAsync"/> 预热）。</summary>
    public static GeoIpDatabase Shared => LazyShared.Value;

    /// <summary>区间条数。</summary>
    public int RangeCount => _starts.Length;

    /// <summary>国家码个数。</summary>
    public int CountryCount => _codeStrings.Length;

    /// <summary>库内全部两位国家码（加载顺序）。</summary>
    public IReadOnlyList<string> CountryCodes => _codeStrings;

    /// <summary>后台预热共享实例，避免首次数据包投影时同步解压。</summary>
    public static Task WarmupAsync() => Task.Run(() => _ = LazyShared.Value);

    /// <summary>按 IPv4 数值查询国家码与地点（省 / 市 / 运营商，未知段为空串）；未收录返回 <c>false</c>。</summary>
    /// <param name="address">主机字节序的 IPv4 地址（如 <c>0x08080808</c> 表示 8.8.8.8）。</param>
    /// <param name="countryCode">命中的两位国家码（大写）。</param>
    /// <param name="location">地点串，形如 <c>省|市|运营商</c>（未知段为空）。</param>
    public bool TryResolve(uint address, out string countryCode, out string location)
    {
        var starts = _starts;
        var low = 0;
        var high = starts.Length - 1;
        while (low <= high)
        {
            var mid = low + ((high - low) >> 1);
            if (starts[mid] <= address)
            {
                if (address <= _ends[mid])
                {
                    countryCode = _codeStrings[_codes[mid]];
                    location = _places[_placeIndexes[mid]];
                    return true;
                }

                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        countryCode = string.Empty;
        location = string.Empty;
        return false;
    }

    /// <summary>按 IPv4 数值查询国家码；未收录返回 <c>false</c>。</summary>
    /// <param name="address">主机字节序的 IPv4 地址。</param>
    /// <param name="countryCode">命中的两位国家码（大写）。</param>
    public bool TryResolve(uint address, out string countryCode) =>
        TryResolve(address, out countryCode, out _);

    /// <summary>按 IPv4 文本查询国家码与地点；格式非法或未收录返回 <c>false</c>。</summary>
    /// <param name="ip">IPv4 文本。</param>
    /// <param name="countryCode">命中的两位国家码（大写）。</param>
    /// <param name="location">地点串，形如 <c>省|市|运营商</c>。</param>
    public bool TryResolve(string? ip, out string countryCode, out string location)
    {
        if (TryParseIpv4(ip, out var address))
        {
            return TryResolve(address, out countryCode, out location);
        }

        countryCode = string.Empty;
        location = string.Empty;
        return false;
    }

    /// <summary>按 IPv4 文本查询国家码；格式非法或未收录返回 <c>false</c>。</summary>
    /// <param name="ip">IPv4 文本。</param>
    /// <param name="countryCode">命中的两位国家码（大写）。</param>
    public bool TryResolve(string? ip, out string countryCode) =>
        TryResolve(ip, out countryCode, out _);

    /// <summary>两位国家码 → 中文名；未登记的国家码原样返回，空值返回空串。</summary>
    /// <param name="countryCode">两位国家码。</param>
    public static string CountryNameZh(string? countryCode)
    {
        if (string.IsNullOrEmpty(countryCode))
        {
            return string.Empty;
        }

        return ZhCountryNames.TryGetValue(countryCode, out var name) ? name : countryCode;
    }

    /// <summary>无分配解析点分十进制 IPv4（严格四段 0–255，不接受空白、符号与 IPv6）。</summary>
    /// <param name="ip">IPv4 文本。</param>
    /// <param name="address">解析结果（主机字节序）。</param>
    public static bool TryParseIpv4(string? ip, out uint address)
    {
        address = 0;
        if (string.IsNullOrEmpty(ip))
        {
            return false;
        }

        var value = 0u;
        var parts = 0;
        var digits = 0;
        foreach (var ch in ip)
        {
            if (ch >= '0' && ch <= '9')
            {
                if (digits == 3)
                {
                    return false;
                }

                value = (value * 10) + (uint)(ch - '0');
                if (value > 255)
                {
                    return false;
                }

                digits++;
            }
            else if (ch == '.')
            {
                if (digits == 0 || parts == 3)
                {
                    return false;
                }

                address = (address << 8) | value;
                parts++;
                value = 0;
                digits = 0;
            }
            else
            {
                return false;
            }
        }

        if (digits == 0 || parts != 3)
        {
            return false;
        }

        address = (address << 8) | value;
        return true;
    }

    private static GeoIpDatabase Load()
    {
        var assembly = typeof(GeoIpDatabase).Assembly;
        using var resource = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"缺少离线归属地资源：{ResourceName}");
        using var gzip = new GZipStream(resource, CompressionMode.Decompress);
        using var buffer = new MemoryStream(8 * 1024 * 1024);
        gzip.CopyTo(buffer);
        if (buffer.Length > MaxDecompressedBytes)
        {
            throw new InvalidOperationException($"离线归属地资源解压后超过上限：{buffer.Length} 字节");
        }

        var data = buffer.GetBuffer();
        var length = (int)buffer.Length;
        if (length < 12
            || data[0] != (byte)'N' || data[1] != (byte)'L' || data[2] != (byte)'G' || data[3] != (byte)'2'
            || data[4] != 2)
        {
            throw new InvalidOperationException("离线归属地资源头部无效（期望 NLG2）");
        }

        var offset = 6;
        var codeCount = ReadUInt16(data, ref offset);
        var codes = new string[codeCount];
        for (var i = 0; i < codeCount; i++)
        {
            EnsureAvailable(length, offset, 2);
            codes[i] = new string([(char)data[offset], (char)data[offset + 1]]);
            offset += 2;
        }

        var placeCount = (int)ReadUInt32(data, ref offset);
        var places = new string[placeCount];
        for (var i = 0; i < placeCount; i++)
        {
            var placeLength = (int)ReadVarInt32(data, length, ref offset);
            EnsureAvailable(length, offset, placeLength);
            places[i] = Encoding.UTF8.GetString(data, offset, placeLength);
            offset += placeLength;
        }

        var rangeCount = (int)ReadUInt32(data, ref offset);
        var unknownCode = Array.IndexOf(codes, "??");
        var starts = new List<uint>(rangeCount);
        var ends = new List<uint>(rangeCount);
        var codeIndexes = new List<byte>(rangeCount);
        var placeIndexes = new List<int>(rangeCount);
        uint nextStart = 0;
        for (var i = 0; i < rangeCount; i++)
        {
            var gap = ReadVarInt32(data, length, ref offset);
            var lengthMinusOne = ReadVarInt32(data, length, ref offset);
            EnsureAvailable(length, offset, 1);
            var codeIndex = data[offset++];
            var placeIndex = (int)ReadVarInt32(data, length, ref offset);
            if (codeIndex >= codeCount)
            {
                throw new InvalidOperationException("离线归属地资源国家码索引越界");
            }

            if (placeIndex >= placeCount)
            {
                throw new InvalidOperationException("离线归属地资源地点索引越界");
            }

            var start = checked(nextStart + gap);
            var end = checked(start + lengthMinusOne);
            nextStart = end == uint.MaxValue ? uint.MaxValue : end + 1;
            if (codeIndex == unknownCode)
            {
                // 保留段（IANA 专用地址等）不收录，查询按未命中处理，与旧库行为一致
                continue;
            }

            starts.Add(start);
            ends.Add(end);
            codeIndexes.Add(codeIndex);
            placeIndexes.Add(placeIndex);
        }

        if (offset != length)
        {
            throw new InvalidOperationException("离线归属地资源尾部存在多余数据");
        }

        return new GeoIpDatabase(codes, places, [.. starts], [.. ends], [.. codeIndexes], [.. placeIndexes]);
    }

    private static ushort ReadUInt16(byte[] data, ref int offset)
    {
        EnsureAvailable(data.Length, offset, 2);
        var value = (ushort)(data[offset] | (data[offset + 1] << 8));
        offset += 2;
        return value;
    }

    private static uint ReadUInt32(byte[] data, ref int offset)
    {
        EnsureAvailable(data.Length, offset, 4);
        var value = (uint)(data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24));
        offset += 4;
        return value;
    }

    private static uint ReadVarInt32(byte[] data, int length, ref int offset)
    {
        var result = 0u;
        var shift = 0;
        while (true)
        {
            EnsureAvailable(length, offset, 1);
            var b = data[offset++];
            result |= (uint)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
            {
                return result;
            }

            shift += 7;
            if (shift > 28)
            {
                throw new InvalidOperationException("离线归属地资源变长整数过长");
            }
        }
    }

    private static void EnsureAvailable(int length, int offset, int count)
    {
        if (offset < 0 || count < 0 || offset + count > length)
        {
            throw new InvalidOperationException("离线归属地资源被截断");
        }
    }
}
