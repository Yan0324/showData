'use strict';

const $ = selector => document.querySelector(selector);
const $$ = selector => Array.from(document.querySelectorAll(selector));
const Data = WeighData;
const palette = ['#12a88e', '#3c82d0', '#e7a532', '#9b72c7', '#dd6b7d', '#4fa7a0'];
const state = {
    records: [], products: new Map(), charts: {}, tab: 'overview',
    page: 1, pageSize: 8, selectedKey: null, demo: false, sources: [],
};
const titles = {
    overview: ['数据总览', '重量变化总览', '按时间查看每一次采集到的原始重量曲线'],
    explorer: ['曲线探索', '原始曲线探索', '对齐、叠加并放大每一次采集到的重量变化'],
    compare: ['产品对比', '产品采集对比', '以产品维度浏览记录数量、峰值和时长'],
};
const axis = {
    axisLine: { lineStyle: { color: '#dbe4ec' } },
    axisTick: { show: false },
    axisLabel: { color: '#8190a4', fontSize: 11, hideOverlap: true },
    splitLine: { lineStyle: { color: '#edf2f6', type: 'dashed' } },
};
const tooltip = {
    trigger: 'axis', confine: true, backgroundColor: '#102540',
    borderWidth: 0, textStyle: { color: '#fff', fontSize: 12 },
    padding: [9, 12],
};
const escapeHtml = value => String(value ?? '').replace(/[&<>"']/g, character => ({
    '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;',
}[character]));
const grams = value => value == null ? null : value / 1000;
const number = (value, digits = 2) => value == null || !Number.isFinite(value) ? '—' : value.toFixed(digits);
const dateText = value => value ? new Date(value).toLocaleString('zh-CN', { hour12: false }) : '时间未知';
const shortDate = value => new Date(value).toLocaleString('zh-CN', {
    month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hour12: false,
});
function setText(id, text) { $('#' + id).textContent = text; }
function message(text) {
    $('#error').textContent = text;
    $('#error').style.display = text ? 'block' : 'none';
}
function records() {
    return Data.filter(state.records, {
        product: $('#productFilter').value, from: $('#fromDate').value, to: $('#toDate').value,
    });
}
function productName(id) { return state.products.get(id)?.name || id; }
function metric(label, value, unit, hint) {
    return '<div class="card kpi"><div class="label">' + label +
        '</div><div class="value">' + value + '<span class="unit">' + unit +
        '</span></div><div class="hint">' + hint + '</div></div>';
}
function baseOption() {
    return {
        color: palette, animationDuration: 300,
        textStyle: { fontFamily: 'Segoe UI, Microsoft YaHei, sans-serif' },
    };
}
function chart(id, option, empty) {
    let instance = state.charts[id];
    if (!instance) {
        instance = echarts.init($('#' + id));
        state.charts[id] = instance;
    }
    const config = { ...baseOption(), ...option };
    if (empty) config.graphic = [{
        type: 'text', left: 'center', top: 'middle',
        style: { text: empty, fill: '#899aad', font: '13px Microsoft YaHei' },
    }];
    instance.setOption(config, { notMerge: true });
}
function zoom() {
    return [
        { type: 'inside', filterMode: 'none' },
        { type: 'slider', height: 16, bottom: 5, borderColor: 'transparent',
            backgroundColor: '#f3f6f9', fillerColor: '#ccece4', showDetail: false },
    ];
}
function lineSeries(record, index, area = false) {
    const series = {
        name: record.id, type: 'line', showSymbol: record.curve.length === 1,
        symbolSize: 5, clip: true, connectNulls: false,
        data: record.curve.map(point => [point[0] / 1000, grams(point[1])]),
        lineStyle: { width: area ? 2.5 : 1.7, opacity: area ? 1 : .72 },
        itemStyle: { color: palette[index % palette.length] },
    };
    if (area) series.areaStyle = {
        color: new echarts.graphic.LinearGradient(0, 0, 0, 1, [
            { offset: 0, color: 'rgba(18,168,142,.20)' }, { offset: 1, color: 'rgba(18,168,142,.01)' },
        ]),
    };
    if (area && record.nominalMg > 0) series.markLine = {
        silent: true, symbol: 'none',
        lineStyle: { type: 'dashed', color: '#d6a449', width: 1 },
        label: { formatter: '参考 ' + number(grams(record.nominalMg), 3) + ' g', position: 'insideEndTop', color: '#ac812f' },
        data: [{ yAxis: grams(record.nominalMg) }],
    };
    return series;
}
function curveAxes() {
    return {
        xAxis: { type: 'value', name: '时间 / s', ...axis, nameTextStyle: { color: '#8190a4' } },
        yAxis: { type: 'value', name: '重量 / g', ...axis, nameTextStyle: { color: '#8190a4' } },
    };
}
function updateFilters() {
    const update = (id, includeAll) => {
        const element = $('#' + id), previous = element.value;
        element.innerHTML = (includeAll ? '<option value="">全部产品</option>' : '') +
            Array.from(state.products.values()).map(product =>
                '<option value="' + escapeHtml(product.id) + '">' + escapeHtml(product.name) + '</option>').join('');
        if (state.products.has(previous)) element.value = previous;
        else element.value = includeAll ? '' : (state.products.keys().next().value || '');
    };
    update('productFilter', true);
    update('exploreProduct', false);
}
function renderMetrics(rows) {
    const groups = Data.groups(rows);
    const pointCount = rows.reduce((sum, row) => sum + (row.sampleCount || 0), 0);
    $('#overviewKpis').innerHTML = [
        metric('记录总数', rows.length.toLocaleString(), '条', '当前筛选范围'),
        metric('产品种类', groups.size, '种', '已识别产品'),
        metric('平均采样时长', number(Data.mean(rows.map(row => row.durationMs)), 0), 'ms', '完整记录均值'),
        metric('采样点总数', pointCount.toLocaleString(), '点', '原始曲线采样'),
    ].join('');
    const product = $('#productFilter').value || $('#exploreProduct').value;
    const selected = groups.get(product) || [];
    const peaks = selected.map(row => grams(row.peakMg));
    $('#exploreKpis').innerHTML = [
        metric('记录数', selected.length, '条', '当前产品'),
        metric('平均峰值', number(Data.mean(peaks), 3), 'g', '原始峰值均值'),
        metric('最高峰值', number(Data.extent(peaks)[1], 3), 'g', '样本最大值'),
        metric('平均时长', number(Data.mean(selected.map(row => row.durationMs)), 0), 'ms', '完整曲线时长'),
    ].join('');
    $('#compareKpis').innerHTML = [
        metric('产品种类', groups.size, '种', '当前筛选范围'),
        metric('记录总数', rows.length, '条', '所有采集记录'),
        metric('含曲线', rows.filter(row => row.curve.length).length, '条', '可绘制原始采样点'),
        metric('平均采样点', rows.length ? Math.round(pointCount / rows.length) : '—', '点', '每条记录均值'),
    ].join('');
}
function renderTimeline(rows) {
    const series = Array.from(Data.groups(rows)).map(([id, values], index) => ({
        name: productName(id), type: 'line', showSymbol: values.length < 25,
        symbolSize: 5, connectNulls: false,
        data: values.filter(row => row.timestamp != null).slice().reverse().map(row => [row.timestamp, grams(row.peakMg)]),
        lineStyle: { width: 2, color: palette[index % palette.length] },
        itemStyle: { color: palette[index % palette.length] },
    }));
    const hasData = rows.some(row => row.timestamp != null && row.peakMg != null);
    chart('timeline', {
        tooltip: { ...tooltip, valueFormatter: value => number(value, 3) + ' g' },
        legend: { type: 'scroll', top: 0, textStyle: { color: '#73839a' }, icon: 'roundRect' },
        grid: { left: 58, right: 24, top: 47, bottom: 65 },
        xAxis: { type: 'time', ...axis, axisLabel: { ...axis.axisLabel, formatter: shortDate } },
        yAxis: { type: 'value', name: '重量 / g', ...axis },
        dataZoom: zoom(), series,
    }, hasData ? '' : '导入数据后显示重量变化');
}
function renderComposition(rows) {
    const data = Array.from(Data.groups(rows)).map(([id, values]) => ({ name: productName(id), value: values.length }));
    chart('composition', {
        tooltip: { trigger: 'item', confine: true },
        legend: { type: 'scroll', bottom: 0, textStyle: { color: '#7c8da1' } },
        series: [{ type: 'pie', radius: ['50%', '73%'], center: ['50%', '44%'],
            label: { show: false }, itemStyle: { borderColor: '#fff', borderWidth: 4, borderRadius: 4 }, data }],
        title: data.length ? { text: String(rows.length), subtext: '采集记录', left: 'center', top: '31%',
            textStyle: { color: '#10233f', fontSize: 28 }, subtextStyle: { color: '#8a9bb0', fontSize: 11 } } : undefined,
    }, data.length ? '' : '暂无产品记录');
}
function renderTable(rows) {
    const query = $('#search').value.trim().toLowerCase();
    const visible = rows.filter(row => (row.id + ' ' + row.productName).toLowerCase().includes(query));
    const pages = Math.max(1, Math.ceil(visible.length / state.pageSize));
    state.page = Math.min(state.page, pages);
    const slice = visible.slice((state.page - 1) * state.pageSize, state.page * state.pageSize);
    $('#recordRows').innerHTML = slice.length ? slice.map((row, index) =>
        '<tr tabindex="0" aria-selected="' + (state.selectedKey === row.key) + '" class="' +
        (state.selectedKey === row.key ? 'selected' : '') + '" data-index="' + index + '">' +
        '<td>' + escapeHtml(dateText(row.measuredAt)) + '</td><td class="product-name">' + escapeHtml(row.productName) +
        '</td><td>' + number(grams(row.peakMg), 3) + ' g</td><td>' + number(grams(row.minMg), 3) +
        ' g</td><td>' + number(row.durationMs, 0) + ' ms</td><td>' + number(row.sampleCount, 0) + '</td></tr>'
    ).join('') : '<tr><td colspan="6" class="empty-row">没有匹配记录</td></tr>';
    const start = visible.length ? (state.page - 1) * state.pageSize + 1 : 0;
    $('#pager').innerHTML = '<span>第 ' + start + '–' + Math.min(state.page * state.pageSize, visible.length) +
        ' 条，共 ' + visible.length + ' 条</span><button data-page="' + (state.page - 1) + '" ' +
        (state.page === 1 ? 'disabled' : '') + ' aria-label="上一页">‹</button><span>' + state.page + ' / ' + pages +
        '</span><button data-page="' + (state.page + 1) + '" ' + (state.page === pages ? 'disabled' : '') + ' aria-label="下一页">›</button>';
    $$('#recordRows tr[data-index]').forEach(element => {
        const select = () => {
            state.selectedKey = slice[Number(element.dataset.index)].key;
            renderTable(rows);
            renderDetail();
        };
        element.onclick = select;
        element.onkeydown = event => { if (event.key === 'Enter' || event.key === ' ') { event.preventDefault(); select(); } };
    });
    $$('#pager button').forEach(element => { element.onclick = () => { state.page = Number(element.dataset.page); renderTable(rows); }; });
}
function renderDetail() {
    const row = state.records.find(record => record.key === state.selectedKey);
    setText('detailTitle', row ? row.productName + ' · ' + row.id : '原始曲线');
    setText('detailMeta', row ? dateText(row.measuredAt) + ' · ' + row.sampleCount + ' 个采样点 · ' +
        number(row.durationMs, 0) + ' ms' : '从上方选择一条记录');
    chart('detailChart', {
        tooltip: { ...tooltip, valueFormatter: value => number(value, 3) + ' g' },
        grid: { left: 58, right: 65, top: 35, bottom: 60 }, ...curveAxes(),
        dataZoom: zoom(), series: row ? [lineSeries(row, 0, true)] : [],
    }, row?.curve.length ? '' : row ? '这条记录没有曲线采样点' : '选择记录后显示完整原始曲线');
}
function overlayTooltip(seriesCount) {
    if (seriesCount <= 12) return { ...tooltip, valueFormatter: value => number(value, 3) + ' g' };
    return {
        ...tooltip,
        formatter: params => {
            const items = params.filter(point => point.value && point.value[1] != null)
                .sort((a, b) => b.value[1] - a.value[1]);
            if (!items.length) return '';
            const shown = items.slice(0, 12);
            return '<b>' + escapeHtml(items[0].axisValue) + ' s</b>' + shown.map(point =>
                '<br/>' + point.marker + escapeHtml(point.seriesName) + ' ' + number(point.value[1], 3) + ' g').join('') +
                (items.length > shown.length ? '<br/>…另有 ' + (items.length - shown.length) + ' 条' : '');
        },
    };
}
function renderExplorer(rows) {
    const product = $('#productFilter').value || $('#exploreProduct').value;
    $('#exploreProduct').disabled = Boolean($('#productFilter').value);
    if (product) $('#exploreProduct').value = product;
    const all = Data.groups(rows).get(product) || [];
    const choice = $('#overlayCount').value;
    const limit = choice === 'all' ? Infinity : Number(choice);
    const overlay = all.filter(row => row.curve.length).slice(0, limit);
    chart('overlay', {
        animation: overlay.length <= 60,
        tooltip: overlayTooltip(overlay.length),
        legend: { type: 'scroll', top: 0, textStyle: { color: '#8594a7' } },
        grid: { left: 58, right: 65, top: 55, bottom: 65 }, ...curveAxes(),
        dataZoom: zoom(), series: overlay.map((row, index) => lineSeries(row, index)),
    }, overlay.length ? '' : '当前产品没有可叠加的曲线');
    const histogram = Data.histogram(all.map(row => grams(row.peakMg)));
    chart('histogram', {
        tooltip: { trigger: 'axis', confine: true },
        grid: { left: 46, right: 15, top: 30, bottom: 46 },
        xAxis: { type: 'category', data: histogram.labels, ...axis,
            axisLabel: { ...axis.axisLabel, rotate: 25 }, name: 'g' },
        yAxis: { type: 'value', minInterval: 1, ...axis },
        series: [{ type: 'bar', data: histogram.counts, barMaxWidth: 30,
            itemStyle: { color: '#74cabc', borderRadius: [4, 4, 0, 0] } }],
    }, histogram.counts.length ? '' : '暂无峰值数据');
    const times = all.filter(row => row.timestamp != null).slice().reverse();
    chart('duration', {
        tooltip: { ...tooltip, valueFormatter: value => number(value, 0) + ' ms' },
        grid: { left: 50, right: 18, top: 30, bottom: 46 },
        xAxis: { type: 'time', ...axis, axisLabel: { ...axis.axisLabel, formatter: shortDate } },
        yAxis: { type: 'value', name: 'ms', ...axis },
        series: [{ type: 'line', showSymbol: false,
            data: times.map(row => [row.timestamp, row.durationMs]),
            lineStyle: { width: 2, color: '#739ad3' }, areaStyle: { color: '#e7eef9' } }],
    }, times.some(row => row.durationMs != null) ? '' : '暂无时长数据');
}
function renderComparison(rows) {
    const grouped = Array.from(Data.groups(rows));
    const names = grouped.map(([id]) => productName(id));
    const box = grouped.map(([, values]) => {
        const sorted = values.map(row => grams(row.peakMg)).filter(value => value != null).sort((a, b) => a - b);
        return sorted.length ? [0, .25, .5, .75, 1].map(value => Data.quantile(sorted, value)) : [null, null, null, null, null];
    });
    chart('boxplot', {
        tooltip: { trigger: 'item', confine: true },
        grid: { left: 58, right: 18, top: 35, bottom: 45 },
        xAxis: { type: 'category', data: names, ...axis },
        yAxis: { type: 'value', name: 'g', ...axis },
        series: [{ type: 'boxplot', data: box, itemStyle: { color: '#c4e8df', borderColor: '#12a88e' } }],
    }, rows.some(row => row.peakMg != null) ? '' : '暂无产品峰值数据');
    chart('productDuration', {
        tooltip: { ...tooltip, valueFormatter: value => number(value, 0) + ' ms' },
        grid: { left: 58, right: 18, top: 35, bottom: 45 },
        xAxis: { type: 'category', data: names, ...axis },
        yAxis: { type: 'value', name: 'ms', ...axis },
        series: [{ type: 'bar', barMaxWidth: 40,
            data: grouped.map(([, values]) => Data.mean(values.map(row => row.durationMs))),
            itemStyle: { color: '#9eb8e5', borderRadius: [5, 5, 0, 0] } }],
    }, rows.some(row => row.durationMs != null) ? '' : '暂无采样时长数据');
    $('#productRows').innerHTML = grouped.map(([id, values]) => {
        const peaks = values.map(row => grams(row.peakMg)), range = Data.extent(peaks);
        return '<tr><td class="product-name">' + escapeHtml(productName(id)) + '</td><td>' + values.length +
            '</td><td>' + number(Data.mean(peaks), 3) + ' g</td><td>' + number(range[0], 3) + ' ~ ' +
            number(range[1], 3) + ' g</td><td>' + number(Data.mean(values.map(row => row.durationMs)), 0) +
            ' ms</td><td>' + number(Data.mean(values.map(row => row.sampleCount)), 0) + '</td></tr>';
    }).join('') || '<tr><td colspan="6" class="empty-row">导入数据后显示产品摘要</td></tr>';
}
function render() {
    const rows = records();
    if (!rows.some(row => row.key === state.selectedKey)) state.selectedKey = rows[0]?.key || null;
    setText('filterCount', rows.length.toLocaleString() + ' 条记录');
    setText('sourceState', state.demo ? '演示数据 · ' + state.records.length + ' 条' : state.records.length ? '已载入 · ' + state.records.length + ' 条' : '等待导入数据');
    setText('meta', state.sources.join('、') + (state.demo ? ' · 演示数据' : ''));
    $('#drop').classList.toggle('demo-data', state.demo);
    renderMetrics(rows);
    if (state.tab === 'overview') { renderTimeline(rows); renderComposition(rows); renderTable(rows); renderDetail(); }
    if (state.tab === 'explorer') renderExplorer(rows);
    if (state.tab === 'compare') renderComparison(rows);
}
function resetFilters() {
    $('#productFilter').value = '';
    $('#fromDate').value = '';
    $('#toDate').value = '';
    $('#search').value = '';
    state.page = 1;
}
function replaceData(merged, sources, demo) {
    state.records = merged.records;
    state.products = merged.products;
    state.sources = sources;
    state.selectedKey = null;
    state.demo = demo;
    updateFilters();
    resetFilters();
    render();
}
function clearData() {
    replaceData({ records: [], products: new Map() }, [], false);
    $('#file').value = '';
    message('');
}
async function loadFiles(files) {
    files = Array.from(files);
    if (!files.length) return;
    try {
        const bundles = await Promise.all(files.map(async file => {
            try {
                return Data.normalize(JSON.parse((await file.text()).replace(/^\uFEFF/, '')), file.name);
            } catch (error) {
                throw new Error(file.name + '：' + error.message);
            }
        }));
        const merged = Data.merge(bundles);
        replaceData(merged, files.map(file => file.name), false);
        message(merged.skipped || merged.duplicates ?
            '已导入。跳过 ' + merged.skipped + ' 条无效记录，合并 ' + merged.duplicates + ' 条重复记录。' : '');
    } catch (error) {
        message('导入失败，原有数据已保留。' + error.message);
    } finally {
        $('#file').value = '';
    }
}
function showDemo() {
    const products = [
        { id: 'demo-5', name: '精密件 · 5 g', nominalG: 5 },
        { id: 'demo-10', name: '标准件 · 10 g', nominalG: 10 },
        { id: 'demo-100', name: '组合件 · 100 g', nominalG: 100 },
    ];
    const measurements = [];
    const start = new Date('2026-12-15T09:00:00+08:00').getTime();
    for (let i = 0; i < 128; i++) {
        const product = products[i % products.length], weight = product.nominalG * 1000;
        const curve = [];
        for (let j = 0; j < 86; j++) {
            const load = j < 10 ? 0 : j < 26 ? (j - 10) / 16 : j < 62 ? 1 : Math.max(0, (82 - j) / 20);
            const noise = Math.sin(j * 1.7 + i) * weight * .003 + Math.sin(i * .8) * weight * .006;
            curve.push([j * 20, Math.round(weight * load + noise)]);
        }
        measurements.push({
            id: 'DEMO-' + String(i + 1).padStart(4, '0'),
            productId: product.id, nominalMg: weight, productName: product.name,
            measuredAt: new Date(start + i * 45000).toISOString(),
            sampleCount: curve.length, curve,
        });
    }
    replaceData(Data.merge([Data.normalize({ schemaVersion: 2, products, measurements }, '演示数据')]), ['内置演示 · 非实际采集'], true);
    message('');
}
function switchTab(tab) {
    state.tab = tab;
    $$('.nav-item').forEach(button => {
        button.classList.toggle('active', button.dataset.tab === tab);
        button.setAttribute('aria-current', button.dataset.tab === tab ? 'page' : 'false');
    });
    $$('.tab').forEach(section => { section.classList.toggle('active', section.id === 'tab-' + tab); });
    const title = titles[tab];
    setText('crumbName', title[0]); setText('pageTitle', title[1]); setText('pageSub', title[2]);
    render();
    requestAnimationFrame(() => Object.values(state.charts).forEach(instance => instance.resize()));
}
$('#pick').onclick = () => $('#file').click();
$('#file').onchange = event => loadFiles(event.target.files);
$('#demo').onclick = showDemo;
$('#clear').onclick = clearData;
$('#reset').onclick = () => { resetFilters(); render(); };
['productFilter', 'fromDate', 'toDate'].forEach(id => {
    $('#' + id).onchange = () => { state.page = 1; render(); };
});
$('#search').oninput = () => { state.page = 1; renderTable(records()); };
$('#exploreProduct').onchange = render;
$('#overlayCount').onchange = () => renderExplorer(records());
$$('.nav-item').forEach(button => { button.onclick = () => switchTab(button.dataset.tab); });
['dragenter', 'dragover'].forEach(type => $('#drop').addEventListener(type, event => {
    event.preventDefault(); $('#drop').classList.add('hot');
}));
$('#drop').ondragleave = () => $('#drop').classList.remove('hot');
$('#drop').ondrop = event => {
    event.preventDefault(); $('#drop').classList.remove('hot'); loadFiles(event.dataTransfer.files);
};
document.addEventListener('dragover', event => event.preventDefault());
document.addEventListener('drop', event => event.preventDefault());
$$('[data-action="save"]').forEach(button => {
    button.setAttribute('aria-label', '保存图表图片');
    button.title = '保存图表图片';
    button.onclick = () => {
        const instance = state.charts[button.dataset.chart];
        if (!instance) return;
        const link = document.createElement('a');
        link.download = 'weighsense-' + button.dataset.chart + '.png';
        link.href = instance.getDataURL({ type: 'png', pixelRatio: 2, backgroundColor: '#fff' });
        link.click();
    };
});
let resizeTimer;
window.addEventListener('resize', () => {
    clearTimeout(resizeTimer);
    resizeTimer = setTimeout(() => Object.values(state.charts).forEach(instance => instance.resize()), 100);
});
setText('clock', new Date().toLocaleDateString('zh-CN', { year: 'numeric', month: 'long', day: 'numeric' }));
render();
const initialData = new URLSearchParams(window.location.search).get('data');
if (initialData) {
    const url = new URL(initialData, window.location.href);
    if (url.origin === window.location.origin && /^https?:$/.test(url.protocol)) {
        fetch(url).then(response => {
            if (!response.ok) throw new Error('数据文件无法读取');
            return response.json();
        }).then(bundle => {
            const normalized = Data.normalize(bundle, url.pathname.split('/').pop());
            replaceData(Data.merge([normalized]), [normalized.name], url.pathname.includes('/sample/'));
        }).catch(error => message('自动载入失败。' + error.message));
    } else message('只支持载入同一站点的数据文件，请使用本地导入。');
}

