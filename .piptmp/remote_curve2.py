#!/usr/bin/env python3
import sqlite3, zlib, struct
c = sqlite3.connect('/tmp/wdiag2/weighsense.db')
c.row_factory = sqlite3.Row

def decode(data):
    raw = zlib.decompress(data, -15)
    pos = 0; pos += 1
    count = struct.unpack_from('<i', raw, pos)[0]; pos += 4
    off = struct.unpack_from('<i', raw, pos)[0]; pos += 4
    wt = struct.unpack_from('<i', raw, pos)[0]; pos += 4
    def varu():
        nonlocal pos
        r = 0; sh = 0
        while True:
            b = raw[pos]; pos += 1
            r |= (b & 0x7F) << sh
            if not b & 0x80: return r
            sh += 7
    def unzig(v): return (v >> 1) ^ -(v & 1)
    pts = [(off, wt)]
    for _ in range(count - 1):
        off += unzig(varu()); wt += unzig(varu()); pts.append((off, wt))
    return pts

for mid in (8, 9, 10, 15, 6):
    r = c.execute("select m.Id,m.Status,m.WeightMg,m.PeakMg,m.MinMg,m.StableMs,m.SampleCount,c.DurationMs,c.Data from Measurement m join MeasurementCurve c on c.MeasurementId=m.Id where m.Id=?", (mid,)).fetchone()
    pts = decode(r['Data'])
    ws = [p[1] for p in pts]
    print(f"id={mid} st={r['Status']} w={r['WeightMg']} peak={r['PeakMg']} min={r['MinMg']} dur={r['DurationMs']}")
    print('   first10', pts[:10])
    print('   last10 ', pts[-10:])
