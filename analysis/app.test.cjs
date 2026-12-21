'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const Data = require('./data.js');

const bundle = {
    schemaVersion: 2,
    products: [{ id: 'p', name: '产品', nominalG: 5 }],
    measurements: [
        { id: 'r', productId: 'p', measuredAt: '2026-12-15T01:00:00Z', curve: [[0, -5], [20, 0], [40, 5100]] },
    ],
};
test('schema 2 uses raw curve values and preserves negatives and zeros', () => {
    const row = Data.normalize(bundle).records[0];
    assert.equal(row.peakMg, 5100);
    assert.equal(row.minMg, -5);
    assert.equal(row.durationMs, 40);
    assert.equal(row.sampleCount, 3);
    assert.equal(row.nominalMg, 5000);
    assert.deepEqual(row.curve[1], [20, 0]);
});
test('explicit zero takes precedence over derived values', () => {
    const row = Data.normalize({ measurements: [{ peakMg: 0, minMg: 0, durationMs: 0, sampleCount: 0, curve: [[0, 8]] }] }).records[0];
    assert.deepEqual([row.peakMg, row.minMg, row.durationMs, row.sampleCount], [0, 0, 0, 0]);
});
test('schema 1 exported sample remains compatible', () => {
    const old = JSON.parse(fs.readFileSync(__dirname + '/sample/sample-export.json', 'utf8').replace(/^\uFEFF/, ''));
    const normalized = Data.normalize(old);
    assert.equal(normalized.records.length, old.measurements.length);
    assert.equal(normalized.records[0].peakMg, old.measurements[0].peakMg);
    assert.equal(normalized.records.filter(row => row.curve.length > 0).length,
        old.measurements.filter(row => Array.isArray(row.curve) && row.curve.length > 0).length);
});
test('invalid files are rejected with an explanation', () => {
    for (const value of [null, [], 'wrong', {}, { schemaVersion: 3, measurements: [] }]) {
        assert.throws(() => Data.normalize(value));
    }
});
test('malformed samples are skipped, sorted and never converted to false zero', () => {
    const row = Data.normalize({ products: [null], measurements: [
        null, { curve: [[40, 4], [null, 2], [2, null], ['x', 3], [-1, 5], [20, 0]] },
    ] });
    assert.equal(row.skipped, 1);
    assert.deepEqual(row.records[0].curve, [[20, 0], [40, 4]]);
});
test('object curve format is accepted', () => {
    const row = Data.normalize({ measurements: [{ curve: [{ offsetMs: 0, weightMg: -1 }] }] }).records[0];
    assert.deepEqual(row.curve, [[0, -1]]);
});
test('merging files deduplicates the same record and preserves the richer curve', () => {
    const rich = Data.normalize(bundle);
    const lean = Data.normalize({ measurements: [{ ...bundle.measurements[0], curve: [] }] });
    const merged = Data.merge([rich, lean]);
    assert.equal(merged.records.length, 1);
    assert.equal(merged.duplicates, 1);
    assert.equal(merged.records[0].curve.length, 3);
});
test('date filtering excludes unknown dates and includes the whole selected day', () => {
    const normalized = Data.normalize({ measurements: [
        { id: 1, measuredAt: '2026-12-15T00:00:00' },
        { id: 2, measuredAt: '2026-12-15T23:59:59.999' },
        { id: 3, measuredAt: '2026-12-16T00:00:00' },
        { id: 4 },
    ] });
    const rows = Data.filter(normalized.records, { from: '2026-12-15', to: '2026-12-15' });
    assert.equal(rows.length, 2);
});
test('histogram accounts for every value including a constant series', () => {
    const values = [0, 1, 2, 3, 4, 5, 6, 7, 8];
    assert.equal(Data.histogram(values).counts.reduce((a, b) => a + b), values.length);
    assert.deepEqual(Data.histogram([5, 5]).counts, [2]);
    assert.deepEqual(Data.histogram([]).counts, []);
});
test('large curves do not use an unbounded argument list', () => {
    const curve = Array.from({ length: 150000 }, (_, index) => [index, index - 1]);
    const row = Data.normalize({ measurements: [{ curve }] }).records[0];
    assert.equal(row.peakMg, 149998);
    assert.equal(row.minMg, -1);
});
function createPage() {
    const nodes = new Map(), charts = new Map();
    function node(id) {
        if (!nodes.has(id)) nodes.set(id, {
            id, value: id === '#overlayCount' ? '8' : '', style: {}, dataset: {}, textContent: '',
            innerHTML: '', classList: { add() {}, remove() {}, toggle() {} },
            setAttribute() {}, addEventListener() {}, click() {},
        });
        return nodes.get(id);
    }
    const saveButtons = ['timeline', 'overlay'].map(id => ({ ...node(id + 'Save'), dataset: { chart: id } }));
    const document = {
        querySelector: node,
        querySelectorAll(selector) { return selector === '[data-action="save"]' ? saveButtons : []; },
        addEventListener() {}, createElement() { return node('download'); },
    };
    const echarts = {
        graphic: { LinearGradient: function () {} },
        init(element) {
            const instance = { setOption(option) { this.option = option; }, resize() {}, getDataURL() { return 'data:image/png;base64,OK'; } };
            charts.set(element.id, instance);
            return instance;
        },
    };
    const context = vm.createContext({
        document, echarts, WeighData: Data, URL, URLSearchParams,
        window: { location: { search: '', href: 'http://localhost/' }, addEventListener() {} },
        requestAnimationFrame: callback => callback(), setTimeout, clearTimeout, console,
    });
    vm.runInContext(fs.readFileSync(__dirname + '/app.js', 'utf8').replace(/^\uFEFF/, ''), context);
    return { context, nodes, charts, node, saveButtons };
}
test('page initializes with an empty state and only renders the visible charts', () => {
    const page = createPage();
    assert.equal(page.charts.size, 3);
    assert.match(page.node('#recordRows').innerHTML, /没有匹配记录/);
});
test('demo shows explicit provenance and uses consistent gram units', () => {
    const page = createPage();
    vm.runInContext('showDemo()', page.context);
    assert.match(page.node('#sourceState').textContent, /演示数据/);
    assert.match(page.node('#exploreKpis').innerHTML, />5\.\d{3}</);
    assert.equal(page.charts.get('#timeline').option.xAxis.type, 'time');
    assert.equal(page.charts.get('#detailChart').option.xAxis.name, '时间 / s');
});
test('switching tabs renders overlay and comparison data', () => {
    const page = createPage();
    vm.runInContext("showDemo(); switchTab('explorer')", page.context);
    assert.equal(page.charts.get('#overlay').option.series.length, 8);
    assert.equal(page.charts.get('#overlay').option.series[0].data[85][0], 1.7);
    vm.runInContext("switchTab('compare')", page.context);
    assert.equal(page.charts.get('#boxplot').option.series[0].data.length, 3);
});
test('overlay can show every curve of the selected product', () => {
    const page = createPage();
    vm.runInContext("showDemo(); switchTab('explorer')", page.context);
    const available = vm.runInContext(
        "Data.groups(records()).get($('#exploreProduct').value).filter(row => row.curve.length).length", page.context);
    assert.ok(available > 12);
    page.node('#overlayCount').value = 'all';
    vm.runInContext('renderExplorer(records())', page.context);
    const option = page.charts.get('#overlay').option;
    assert.equal(option.series.length, available);
    assert.equal(typeof option.tooltip.formatter, 'function');
});
test('imported product names and IDs are escaped in tables', () => {
    const page = createPage();
    const payload = { measurements: [{ id: '<img src=x onerror=1>', productName: '<script>bad</script>', curve: [[0, 1]] }] };
    page.context.testBundle = payload;
    vm.runInContext('replaceData(Data.merge([Data.normalize(testBundle)]), [], false)', page.context);
    assert.doesNotMatch(page.node('#recordRows').innerHTML, /<script>/);
    assert.match(page.node('#recordRows').innerHTML, /&lt;script&gt;/);
});
test('failed multi-file import leaves current data in place', async () => {
    const page = createPage();
    vm.runInContext('showDemo()', page.context);
    const before = page.node('#sourceState').textContent;
    page.context.files = [
        { name: 'valid.json', text: async () => JSON.stringify(bundle) },
        { name: 'invalid.json', text: async () => '{}' },
    ];
    await vm.runInContext('loadFiles(files)', page.context);
    assert.equal(page.node('#sourceState').textContent, before);
    assert.match(page.node('#error').textContent, /原有数据已保留/);
    assert.match(page.node('#error').textContent, /invalid\.json/);
});

test('JSON files with a UTF-8 BOM import correctly', async () => {
    const page = createPage();
    page.context.files = [{ name: 'bom.json', text: async () => '\uFEFF' + JSON.stringify(bundle) }];
    await vm.runInContext('loadFiles(files)', page.context);
    assert.equal(page.node('#sourceState').textContent, '已载入 · 1 条');
    assert.equal(page.node('#error').textContent, '');
});
test('clear resets record detail and all filters', () => {
    const page = createPage();
    vm.runInContext('showDemo(); clearData()', page.context);
    assert.equal(page.node('#sourceState').textContent, '等待导入数据');
    assert.equal(page.node('#search').value, '');
    assert.match(page.node('#detailMeta').textContent, /选择/);
});
test('save image uses the supported ECharts image API', () => {
    const page = createPage();
    page.saveButtons[0].onclick();
    assert.equal(page.node('download').download, 'weighsense-timeline.png');
    assert.match(page.node('download').href, /^data:image\/png/);
});

