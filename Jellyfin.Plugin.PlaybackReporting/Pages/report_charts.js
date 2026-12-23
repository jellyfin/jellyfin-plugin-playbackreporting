/*
Copyright(C) 2018

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU General Public License as published by
the Free Software Foundation, either version 3 of the License.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
GNU General Public License for more details.

You should have received a copy of the GNU General Public License
along with this program. If not, see<http://www.gnu.org/licenses/>.
*/

import {
    button,
    dayName,
    div,
    duration,
    el,
    empty,
    id,
    nfmt,
    report,
    scaleMax,
    select,
    sum,
    text,
    zoneParams
} from './configurationpage?name=report_ui.js';

export const groups = [
    ['UserId/BreakdownReport', 'User'],
    ['MoviesReport', 'Movie'],
    ['GetTvShowsReport', 'TV show'],
    ['ItemType/BreakdownReport', 'Media type'],
    ['PlaybackMethod/BreakdownReport', 'Playback method'],
    ['ClientName/BreakdownReport', 'Client'],
    ['DeviceName/BreakdownReport', 'Device']
];
const colors = [
    '#32c3eb',
    '#a695f5',
    '#41cfb3',
    '#f1b76d',
    '#ef8598',
    '#6da6fa',
    '#cee986',
    '#ed9ecc',
    '#f18b5d',
    '#b0beca'
];
const weekdays = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];
const hourLabel = new Intl.DateTimeFormat(undefined, { hour: 'numeric', timeZone: 'UTC' });
const hr = (hour) => hourLabel.format(new Date(Date.UTC(2000, 0, 2, hour)));
const dot = (color) => {
    const n = text('ar-dot');
    n.style.backgroundColor = color;
    return n;
};
const panel = (title, ...items) => el('section', 'ar-panel', el('h3', '', title), ...items);
const chartColor = (index) => colors[index % colors.length];
// Native, responsive graphics. Every chart has a text equivalent. A tap anywhere
// in a column selects it; the full-size picker and arrow keys reach narrow columns.
function series(heading, labels, stacks, format, state, name, after, defaultIndex) {
    const data = labels.map((_, i) => sum(stacks.map((s) => Number(s.values[i]) || 0)));
    const peak = scaleMax(data);
    if (!peak || !data.length) return panel(heading, empty());
    const row = div('ar-columns');
    const top = peak <= 3 ? peak : Math.ceil(peak / 2) * 2;
    const marks = div('ar-axis', text('', format(top)), text('', top % 2 ? '' : format(top / 2)), text('', format(0)));
    const scale = div('ar-x');
    const tickCount = Math.min(3, labels.length);
    for (let i = 0; i < tickCount; i++) {
        const tick = Math.round((i * (labels.length - 1)) / Math.max(tickCount - 1, 1));
        scale.append(text('', labels[tick]));
    }
    const field = div('ar-plot', marks, row, scale);
    field.setAttribute('aria-hidden', 'true');
    const picker = select(
        heading,
        labels.map((t, i) => [i, t]),
        0
    );
    const output = el('strong', 'ar-output');
    output.setAttribute('aria-live', 'polite');
    const detail = div('ar-legend');
    const cols = data.map((value, i) => {
        const box = div('ar-col');
        box.title = `${labels[i]}: ${format(value)}`;
        for (const s of stacks) {
            if (s.values[i] > 0) {
                const seg = text('');
                seg.style.height = `${(100 * s.values[i]) / top}%`;
                seg.style.backgroundColor = s.color;
                box.append(seg);
            }
        }
        row.append(box);
        return box;
    });
    const move = (n) => choose(Math.max(0, Math.min(data.length - 1, Number(picker.value) + n)));
    const prev = button('ar-step', '‹', () => move(-1), 'Previous interval');
    const next = button('ar-step', '›', () => move(1), 'Next interval');
    function choose(index) {
        const i = Math.max(0, Math.min(labels.length - 1, index));
        state[name] = labels[i];
        picker.value = String(i);
        prev.disabled = i === 0;
        next.disabled = i === data.length - 1;
        for (let j = 0; j < cols.length; j++) cols[j].classList.toggle('ar-selected', i === j);
        output.textContent = format(data[i]);
        detail.replaceChildren();
        if (after) after(detail, i);
    }
    picker.addEventListener('change', () => choose(Number(picker.value)));
    row.addEventListener('click', (event) => {
        const r = row.getBoundingClientRect();
        choose(Math.floor((labels.length * (event.clientX - r.left)) / r.width));
    });
    const index = labels.indexOf(state[name]);
    choose(index < 0 ? (defaultIndex ?? data.indexOf(peak)) : index);
    const card = panel(heading, field, div('ar-readout', prev, picker, next, output), after && detail);
    card.dataset.sum = String(sum(data));
    card.dataset.points = String(labels.length);
    return card;
}
export function donut(heading, raw, prop, format) {
    const list = raw.filter((r) => r[prop] > 0).sort((a, b) => b[prop] - a[prop]);
    const total = sum(list.map((a) => a[prop]));
    if (!total) return panel(heading, empty());
    const items = list
        .slice(0, 10)
        .map((item, i) => ({ ...item, color: chartColor(raw.length <= 10 ? raw.indexOf(item) : i) }));
    if (list.length > 10) items.push({ label: 'Other', [prop]: sum(list.slice(10).map((a) => a[prop])) });
    const ring = div('ar-ring', div('ar-hole', el('strong', '', format(total)), text('ar-dim', 'Total')));
    const legend = div('ar-key');
    let at = 0;
    const stops = [];
    items.forEach((item) => {
        const end = at + (100 * item[prop]) / total,
            color = item.color || '#64748b';
        stops.push(`${color} ${at}% ${end}%`);
        at = end;
        legend.append(
            div('ar-line', dot(color), text('', item.label || 'Unknown'), el('strong', '', format(item[prop])))
        );
    });
    ring.style.backgroundImage = `conic-gradient(${stops.join(',')})`;
    const result = panel(heading, ring, legend);
    result.dataset.sum = String(total);
    return result;
}
export function usage(matrix, state) {
    const buckets = Array(168).fill(0);
    for (const [key, value] of Object.entries(matrix)) {
        const [d, h] = key.split('-').map(Number);
        buckets[24 * d + h] += Number(value);
    }
    const hours = Array.from({ length: 24 }, (_, i) => i);
    const byDay = weekdays.map((_, d) => sum(buckets.slice(d * 24, (d + 1) * 24)));
    const byHour = hours.map((h) => sum(weekdays.map((_, d) => buckets[d * 24 + h])));
    if (!sum(byDay)) return empty();
    const graph = (name, labels, values, index) =>
        series(name, labels, [{ values, color: chartColor(index) }], duration, state, name);
    const heat = div('ar-heat');
    const head = div('ar-heat ar-heat-head', text('', ''), ...weekdays.map((day) => text('', day)));
    const readout = div('ar-heat-value');
    readout.setAttribute('aria-live', 'polite');
    const max = scaleMax(buckets);
    const chosen = state.hourOfWeek ?? buckets.indexOf(max);
    let last;
    hours.forEach((h) => {
        heat.append(text('', hr(h)));
        weekdays.forEach((day, d) => {
            const index = d * 24 + h,
                val = buckets[index],
                message = `${day}, ${hr(h)} · ${duration(val, true)}`;
            const cell = button('ar-bin', '', null, message);
            const show = () => {
                last?.classList.remove('ar-current');
                last?.setAttribute('aria-pressed', 'false');
                last = cell;
                cell.classList.add('ar-current');
                cell.setAttribute('aria-pressed', 'true');
                state.hourOfWeek = index;
                readout.textContent = message;
            };
            cell.addEventListener('click', show);
            cell.setAttribute('aria-pressed', 'false');
            if (val) cell.style.backgroundColor = `rgba(41,182,220,${0.23 + 0.77 * Math.sqrt(val / max)})`;
            if (index === chosen) show();
            heat.append(cell);
        });
    });
    return div(
        'ar-columns2',
        div('ar-report', graph('By day of week', weekdays, byDay, 0), graph('By hour', hours.map(hr), byHour, 2)),
        panel('Weekly pattern', div('ar-heat-header', readout, head), heat)
    );
}
export function histogram(bins, state) {
    const max = scaleMax(Object.keys(bins).map(Number));
    if (!Number.isSafeInteger(max) || max > 10000) return empty('Unexpected duration range.');
    const values = Array.from({ length: max + 1 }, (_, i) => Number(bins[i]) || 0);
    const labels = values.map((_, i) => `${5 * i}–${5 * i + 4}m`);
    return series('Plays per 5-minute interval', labels, [{ values, color: chartColor(1) }], nfmt, state, 'duration');
}
// Preserve the plugin's per-play removal control. Require an explicit action,
// confirm it, and restrict deletion to the selected record and user.
function removeButton(row, user, reload) {
    const rowId = String(row.RowId);
    if (
        !row.RecordedAt ||
        !/^[1-9]\d*$/.test(rowId) ||
        !/^[a-f0-9]{32}$/.test(user) ||
        !/^[a-f0-9]{32}$/.test(id(row.Id))
    )
        return null;
    const remove = button('ar-remove', 'Remove', async () => {
        if (!window.confirm(`Remove this play of “${row.Name}” from Playback Reporting?`)) return;
        remove.disabled = true;
        try {
            const api = window.ApiClient;
            await api.ajax({
                type: 'DELETE',
                url: api.getUrl(`user_usage_stats/plays/${rowId}`, {
                    userId: user,
                    itemId: id(row.Id),
                    recordedAt: row.RecordedAt
                })
            });
            reload();
        } catch {
            remove.disabled = false;
            window.alert('Could not remove the play.');
        }
    });
    return remove;
}
async function playDetails(box, day, user, filter, stillActive, reload) {
    if (!/^[\da-f]{32}$/.test(id(user)) || !/^\d{4}-\d\d-\d\d$/.test(day)) return;
    box.replaceChildren(text('ar-dim', 'Loading plays…'));
    try {
        const items = await report(`${id(user)}/${day}/GetItems`, { filter, ...zoneParams(day) });
        if (!stillActive() || !box.isConnected || box.hidden) return;
        box.replaceChildren(
            ...items.map((r) =>
                div(
                    'ar-play',
                    div('ar-now', text('', r.Time), el('strong', '', duration(r.Duration, true))),
                    div('ar-title', r.Name),
                    div('ar-dim', [r.Type, r.Client, r.Device, r.Method].filter(Boolean).join(' · ')),
                    removeButton(r, id(user), reload)
                )
            )
        );
        if (!items.length) box.append(empty());
    } catch {
        if (stillActive() && box.isConnected && !box.hidden)
            box.replaceChildren(empty('Could not load plays. Tap the user to retry.'));
    }
}
export function playback(raw, isTime, state, filter, stillActive) {
    const people = raw.filter((u) => u.user_id !== 'labels_user');
    const dates = Object.keys(raw[0]?.user_usage || {}).sort();
    if (!people.length || !dates.length) return empty();
    const values = people.map((u, k) => ({
        name: u.user_name,
        user: u.user_id,
        color: chartColor(k),
        values: dates.map((d) => Number(u.user_usage[d]) || 0)
    }));
    const format = isTime ? duration : nfmt;
    const totalByDay = dates.map((_, j) => sum(values.map((v) => v.values[j])));
    let newest = dates.length - 1;
    while (newest > 0 && !totalByDay[newest]) newest--;
    function details(parent, index) {
        parent.append(text('ar-dim', `Select a user to see plays on ${dayName(dates[index])}.`));
        for (const person of values) {
            const count = person.values[index],
                box = div('ar-details'),
                key = person.user + dates[index];
            const arrow = text('ar-sign', '+');
            arrow.setAttribute('aria-hidden', 'true');
            const toggle = button('ar-person-line', dot(person.color));
            const show = (selected) => {
                toggle.setAttribute('aria-expanded', String(selected));
                arrow.textContent = selected ? '−' : '+';
                box.hidden = !selected;
                if (selected) playDetails(box, dates[index], person.user, filter, stillActive, state.reload);
                else box.replaceChildren();
            };
            toggle.addEventListener('click', () => {
                const open = toggle.getAttribute('aria-expanded') !== 'true';
                if (open) state.open.add(key);
                else state.open.delete(key);
                show(open);
            });
            toggle.append(text('', person.name), el('strong', '', format(count)), arrow);
            toggle.disabled = !count;
            parent.append(toggle, box);
            show(count > 0 && state.open.has(key));
        }
    }
    return series(
        isTime ? 'Watch time by day' : 'Plays by day',
        dates.map(dayName),
        values,
        format,
        state,
        'day',
        details,
        newest
    );
}
