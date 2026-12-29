#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""把离线 IPv4 国家归属库 CSV 转成 NetLens 内嵌紧凑二进制（gzip）。

数据源：@ip-location-db/iptoasn-country（https://github.com/sapics/ip-location-db，
        npm 包 `@ip-location-db/iptoasn-country`，许可 PDDL-1.0，公有领域奉献）。
CSV 列：start_ip,end_ip,country_code（按 start_ip 升序、区间互不重叠）。

用法：
    python tools/build-geoip-db.py <iptoasn-country-ipv4.csv> <输出 .geo 文件>

输出格式（gzip 压缩后的二进制，全部小端）：
    magic     4 字节  "NLG1"
    version   1 字节  1
    reserved  1 字节  0
    codes     ushort  国家码个数 N
              之后 N * 2 字节 ASCII 国家码（两位）
    ranges    uint    区间条数 M
              之后 M 条：varint(gap) + varint(length) + byte(codeIndex)
              gap = start - (上一区间 end + 1)，首条以 0 为基准；length = end - start。
读端：src/NetLens.Modules.Knowledge/Geo/GeoIpDatabase.cs。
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


def main(argv: list[str]) -> int:
    if len(argv) != 3:
        print(__doc__)
        return 2

    source, target = argv[1], argv[2]
    codes: list[str] = []
    code_index: dict[str, int] = {}
    ranges: list[tuple[int, int, int]] = []
    previous_start = -1

    with open(source, "r", encoding="ascii") as handle:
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
            if start > end or start < previous_start:
                raise SystemExit(f"line {line_no}: ranges not sorted/overlapping")
            if ranges and start <= ranges[-1][1]:
                raise SystemExit(f"line {line_no}: ranges overlap previous")
            previous_start = start
            if code not in code_index:
                code_index[code] = len(codes)
                codes.append(code)
            ranges.append((start, end, code_index[code]))

    if len(codes) > 255 or len(ranges) > 0xFFFFFFFF:
        raise SystemExit("dataset exceeds format limits")

    body = bytearray()
    body += b"NLG1"
    body.append(1)
    body.append(0)
    body += struct.pack("<H", len(codes))
    for code in codes:
        body += code.encode("ascii")
    body += struct.pack("<I", len(ranges))
    next_start = 0
    for start, end, index in ranges:
        gap = start - next_start
        if gap < 0:
            raise SystemExit("range gap underflow")
        body += varint(gap)
        body += varint(end - start)
        body.append(index)
        next_start = end + 1

    compressed = gzip.compress(bytes(body), compresslevel=9, mtime=0)
    with open(target, "wb") as handle:
        handle.write(compressed)
    print(f"ranges={len(ranges)} codes={len(codes)} raw={len(body)} gzip={len(compressed)} -> {target}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
