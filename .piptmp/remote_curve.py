#!/usr/bin/env python3
import sqlite3, zlib, struct

c = sqlite3.connect('/tmp/wdiag2/weighsense.db')
c.row_factory = sqlite3.Row

def decode(data):
    raw = zlib.decompress(data, -15)
    pos = 0
    ver = raw[pos]; pos += 1
    count = struct.unpack_from('<i', raw, pos)[0]; pos += 4
    off = struct.unpack_from('<i', raw, pos)[0]; pos += 4
    wt = struct.unpack_from('<i', raw, pos)[0]; pos += 4
    def varu():
        nonlocal pos
        res = 0; shift = 0
        while True:
            b = raw[pos]; pos += 1
            res |= (b & 0x7F) << shift
            if not (b & 0x80):
                return res
            shift += 7
    def unzig(v):
        return (v >> 1) ^ -(v & 1)
    pts = [(off, wt)]
    for _ in range(count - 1):
        off += unzig(varu())
        wt += unzig(varu())
        pts.append((off, wt))
    return pts

rows = list(c.execute("select m.Id, m.SessionId, m.MeasuredAt, m.Status, m.NominalMg, m.WeightMg, c.PointCount, c.SampleIntervalMs, c.DurationMs, c.Data from Measurement m join MeasurementCurve c on c.MeasurementId=m.Id order by m.Id desc limit 4"))
for r in rows:
    pts = decode(r['Data'])
    print(f"== id={r['Id']} session={r['SessionId']} status={r['Status']} nominal={r['NominalMg']} weight={r['WeightMg']} pts={r['PointCount']} interval={r['SampleIntervalMs']} dur={r['DurationMs']}")
    print('   ', [(p[0], p[1]) for p in pts])
