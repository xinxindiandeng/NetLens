#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""把离线 IPv4 归属库转成 NetLens 内嵌紧凑二进制（gzip，格式 NLG2）。

支持两种输入：
1. ip2region v4 xdb（推荐）：https://github.com/lionsoul2014/ip2region 的
   data/ip2region_v4.xdb（Apache-2.0），记录形如 `国家|省份|城市|运营商|国家码`，
   可提供城市与运营商粒度。
2. 国家码 CSV（兼容旧数据源 @ip-location-db/iptoasn-country，PDDL-1.0）：
   列 start_ip,end_ip,country_code；省市运营商记为未知。

用法：
    python tools/build-geoip-db.py <ip2region_v4.xdb|iptoasn-country-ipv4.csv> <输出 .geo>

输出格式（gzip 压缩后的二进制，全部小端）：
    magic     4 字节  "NLG2"
    version   1 字节  2
    reserved  1 字节  0
    codes     ushort  国家码个数 N
              之后 N * 2 字节 ASCII 国家码（两位）
    strings   uint    地点串个数 S
              之后 S 条：varint(len) + UTF-8 字节（"省|市|运营商"，未知段为空）
    ranges    uint    区间条数 M
              之后 M 条：varint(gap) + varint(length) + byte(codeIndex) + varint(stringIndex)
              gap = start - (上一区间 end + 1)，首条以 0 为基准；length = end - start。
读端：src/NetLens.Modules.Knowledge/geo/GeoIpDatabase.cs。
"""
import gzip
import struct
import sys


def varint(value: int) -> bytes:
    out = bytearray()
    while True:
        b = value & 0x7F
        value >>= 7
        if value:
            out.append(b | 0x80)
        else:
            out.append(b)
            return bytes(out)


def parse_ipv4(text: str) -> int:
    parts = text.split(".")
    if len(parts) != 4:
        raise ValueError(f"bad ipv4: {text}")
    value = 0
    for part in parts:
        octet = int(part)
        if not 0 <= octet <= 255:
            raise ValueError(f"bad ipv4: {text}")
        value = (value << 8) | octet
    return value


def clean(segment: str) -> str:
    segment = segment.strip()
    return "" if segment in ("", "0") else segment


def read_xdb(path: str) -> list[tuple[int, int, str, str, str, str]]:
    """解析 ip2region v4 xdb：header 256B → 向量索引 65536×8B → 索引块 14B → 数据区。"""
    with open(path, "rb") as handle:
        data = handle.read()
    version, _policy, _build, index_start, index_end, ip_version, ptr_bytes = struct.unpack_from(
        "<HHIIIHH", data, 0
    )
    if ip_version != 4 or ptr_bytes != 4:
        raise SystemExit(f"仅支持 IPv4 / 4 字节指针的 xdb（ipVersion={ip_version}, ptrBytes={ptr_bytes}）")

    records: list[tuple[int, int, str, str, str, str]] = []
    previous_end = -1
    offset = index_start
    while offset <= index_end:
        start, end, data_len, data_ptr = struct.unpack_from("<IIHI", data, offset)
        text = data[data_ptr : data_ptr + data_len].decode("utf-8")
        parts = text.split("|")
        code = parts[4].strip().upper() if len(parts) >= 5 else ""
        if len(code) != 2:
            # 保留段（如 Reserved|Reserved|Reserved|0|0）没有国家码，记为未知而不是中断导出
            code = "??"
        province = clean(parts[1]) if len(parts) >= 3 else ""
        city = clean(parts[2]) if len(parts) >= 3 else ""
        isp = clean(parts[3]) if len(parts) >= 4 else ""
        if start > end or start <= previous_end:
            raise SystemExit(f"索引块 {offset}：区间乱序或重叠")
        previous_end = end
        records.append((start, end, code, province, city, isp))
        offset += 14
    return records


def read_csv(path: str) -> list[tuple[int, int, str, str, str, str]]:
    records: list[tuple[int, int, str, str, str, str]] = []
    previous_end = -1
    with open(path, "r", encoding="ascii") as handle:
        for line_no, line in enumerate(handle, 1):
            line = line.strip()
            if not line:
                continue
            try:
                start_text, end_text, code = line.split(",")
                start = parse_ipv4(start_text)
                end = parse_ipv4(end_text)
            except ValueError as exc:
                raise SystemExit(f"line {line_no}: {exc}") from exc
            if len(code) != 2 or not code.isalpha() or not code.isupper():
                raise SystemExit(f"line {line_no}: bad country code {code!r}")
            if start > end or start <= previous_end:
                raise SystemExit(f"line {line_no}: ranges not sorted/overlapping")
            previous_end = end
            records.append((start, end, code, "", "", ""))
    return records


def write_nlg2(records: list[tuple[int, int, str, str, str, str]], target: str) -> None:
    codes: list[str] = []
    code_index: dict[str, int] = {}
    places: list[str] = []
    place_index: dict[str, int] = {}
    prepared: list[tuple[int, int, int, int]] = []
    next_start = 0
    for start, end, code, province, city, isp in records:
        if code not in code_index:
            code_index[code] = len(codes)
            codes.append(code)
        place = f"{province}|{city}|{isp}"
        if place not in place_index:
            place_index[place] = len(places)
            places.append(place)
        if start < next_start:
            raise SystemExit("range gap underflow")
        prepared.append((start - next_start, end - start, code_index[code], place_index[place]))
        next_start = end + 1

    if len(codes) > 255:
        raise SystemExit("too many country codes for NLG2")

    body = bytearray()
    body += b"NLG2"
    body.append(2)
    body.append(0)
    body += struct.pack("<H", len(codes))
    for code in codes:
        body += code.encode("ascii")
    body += struct.pack("<I", len(places))
    for place in places:
        raw = place.encode("utf-8")
        body += varint(len(raw))
        body += raw
    body += struct.pack("<I", len(prepared))
    for gap, length, code_id, place_id in prepared:
        body += varint(gap)
        body += varint(length)
        body.append(code_id)
        body += varint(place_id)

    compressed = gzip.compress(bytes(body), compresslevel=9, mtime=0)
    with open(target, "wb") as handle:
        handle.write(compressed)
    print(
        f"ranges={len(prepared)} codes={len(codes)} places={len(places)} "
        f"raw={len(body)} gzip={len(compressed)} -> {target}"
    )


def main(argv: list[str]) -> int:
    if len(argv) != 3:
        print(__doc__)
        return 2

    source, target = argv[1], argv[2]
    records = read_xdb(source) if source.lower().endswith(".xdb") else read_csv(source)
    write_nlg2(records, target)
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
