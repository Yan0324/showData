/* Local data preparation. Weight values stay in mg until chart presentation. */
(function (root, factory) {
    const api = factory();
    if (typeof module === 'object' && module.exports) module.exports = api;
    else root.WeighData = api;
})(typeof globalThis !== 'undefined' ? globalThis : this, function () {
    'use strict';
    function finite(value) {
        if (value == null || value === '' || typeof value === 'boolean') return null;
        const number = Number(value);
        return Number.isFinite(number) ? number : null;
    }
    function extent(values) {
        let min = Infinity, max = -Infinity;
        for (const value of values) {
            if (value == null || !Number.isFinite(value)) continue;
            min = Math.min(min, value);
            max = Math.max(max, value);
        }
        return min === Infinity ? [null, null] : [min, max];
    }
    function mean(values) {
        let sum = 0, count = 0;
        for (const value of values) {
            if (value == null || !Number.isFinite(value)) continue;
            sum += value;
            count++;
        }
        return count ? sum / count : null;
    }
    function quantile(sorted, fraction) {
        if (!sorted.length) return null;
        const position = (sorted.length - 1) * fraction;
        const lower = Math.floor(position);
        return sorted[lower] + (sorted[Math.min(lower + 1, sorted.length - 1)] - sorted[lower]) * (position - lower);
    }
    function normalize(bundle, sourceName) {
        if (!bundle || typeof bundle !== 'object' || Array.isArray(bundle)) {
            throw new Error('文件内容需要是一个导出对象');
        }
        if (bundle.schemaVersion != null && ![1, 2].includes(Number(bundle.schemaVersion))) {
            throw new Error('暂不支持此导出版本');
        }
        const source = Array.isArray(bundle.measurements) ? bundle.measurements : bundle.records;
        if (!Array.isArray(source)) throw new Error('文件缺少 measurements 记录列表');
        const products = new Map();
        for (const p of Array.isArray(bundle.products) ? bundle.products : []) {
            if (!p || p.id == null) continue;
            const id = String(p.id);
            products.set(id, {
                id,
                name: String(p.name || id),
                nominalMg: finite(p.nominalMg) ?? (finite(p.nominalG) == null ? null : finite(p.nominalG) * 1000),
            });
        }
        const records = [];
        let skipped = 0;
        source.forEach(function (m, index) {
            if (!m || typeof m !== 'object' || Array.isArray(m)) { skipped++; return; }
            const productId = String(m.productId ?? m.standardId ?? 'unknown');
            if (!products.has(productId)) {
                products.set(productId, { id: productId, name: String(m.productName || productId), nominalMg: finite(m.nominalMg) });
            }
            const rawCurve = Array.isArray(m.curve) ? m.curve : Array.isArray(m.points) ? m.points : [];
            const curve = [];
            for (const p of rawCurve) {
                if (!p || typeof p !== 'object') continue;
                const offset = finite(Array.isArray(p) ? p[0] : p.offsetMs);
                const weight = finite(Array.isArray(p) ? p[1] : p.weightMg);
                if (offset != null && offset >= 0 && weight != null) curve.push([offset, weight]);
            }
            curve.sort(function (a, b) { return a[0] - b[0]; });
            const [curveMin, curveMax] = extent(curve.map(function (p) { return p[1]; }));
            const time = m.measuredAt ?? m.time ?? m.createdAt;
            const timestamp = time == null ? null : new Date(time).getTime();
            const measuredAt = Number.isFinite(timestamp) ? new Date(timestamp).toISOString() : null;
            const id = String(m.id ?? ((sourceName || 'record') + '-' + (index + 1)));
            const product = products.get(productId);
            records.push({
                id,
                key: JSON.stringify([productId, id, measuredAt]),
                productId,
                productName: String(m.productName || product.name),
                measuredAt,
                timestamp: Number.isFinite(timestamp) ? timestamp : null,
                nominalMg: finite(m.nominalMg) ?? product.nominalMg,
                peakMg: finite(m.peakMg) ?? curveMax ?? finite(m.weightMg),
                minMg: finite(m.minMg) ?? curveMin,
                durationMs: finite(m.durationMs) ?? (curve.length ? curve[curve.length - 1][0] : null),
                sampleCount: finite(m.sampleCount) ?? curve.length,
                curve,
            });
        });
        return { products, records, skipped, name: sourceName || '导入文件' };
    }
    function merge(bundles) {
        const products = new Map(), records = new Map();
        let skipped = 0, duplicates = 0;
        for (const bundle of bundles) {
            bundle.products.forEach(function (p, id) { products.set(id, p); });
            for (const r of bundle.records) {
                if (records.has(r.key)) duplicates++;
                const previous = records.get(r.key);
                if (!previous || previous.curve.length <= r.curve.length) records.set(r.key, r);
            }
            skipped += bundle.skipped;
        }
        return { products, records: Array.from(records.values()), skipped, duplicates };
    }
    function filter(records, options) {
        const product = options.product || '';
        const from = options.from ? new Date(options.from + 'T00:00:00').getTime() : null;
        const until = options.to ? new Date(options.to + 'T00:00:00').getTime() : null;
        let end = null;
        if (until != null) {
            const nextDay = new Date(until);
            nextDay.setDate(nextDay.getDate() + 1);
            end = nextDay.getTime();
        }
        return records.filter(function (r) {
            return (!product || r.productId === product)
                && (from == null || (r.timestamp != null && r.timestamp >= from))
                && (end == null || (r.timestamp != null && r.timestamp < end));
        }).sort(function (a, b) { return (b.timestamp ?? -Infinity) - (a.timestamp ?? -Infinity); });
    }
    function groups(records) {
        const result = new Map();
        for (const record of records) {
            if (!result.has(record.productId)) result.set(record.productId, []);
            result.get(record.productId).push(record);
        }
        return result;
    }
    function histogram(values, count) {
        values = values.filter(function (v) { return v != null && Number.isFinite(v); });
        const [min, max] = extent(values);
        if (min == null) return { labels: [], counts: [], ranges: [] };
        if (min === max) return { labels: [min.toFixed(3)], counts: [values.length], ranges: [[min, max]] };
        count = count || Math.min(12, Math.max(4, Math.ceil(Math.sqrt(values.length))));
        const step = (max - min) / count;
        const counts = Array(count).fill(0);
        values.forEach(function (v) { counts[Math.min(count - 1, Math.floor((v - min) / step))]++; });
        const ranges = counts.map(function (_, i) { return [min + i * step, min + (i + 1) * step]; });
        return {
            labels: ranges.map(function (range) { return range[0].toFixed(3); }),
            counts,
            ranges,
        };
    }
    return { finite, extent, mean, quantile, normalize, merge, filter, groups, histogram };
});

