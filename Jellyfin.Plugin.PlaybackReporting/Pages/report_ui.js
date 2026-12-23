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

export const tabs = [
    ['user_report', 'Users', 'User Report'],
    ['user_playback_report', 'Playback', 'Playback'],
    ['breakdown_report', 'Breakdown', 'Breakdown'],
    ['hourly_usage_report', 'Usage', 'Usage'],
    ['duration_histogram_report', 'Duration', 'Session duration'],
    ['custom_query', 'Query'],
    ['playback_report_settings', 'Settings']
];
const fmt = (options) => new Intl.DateTimeFormat(undefined, options);
const timezone = () => Intl.DateTimeFormat().resolvedOptions().timeZone;
export const shortDay = fmt({ month: 'short', day: 'numeric' });
export const shortTime = fmt({ hour: 'numeric', minute: '2-digit' });
export const clock = fmt({ hour: 'numeric', minute: '2-digit', second: '2-digit' });
export function localDate(date = new Date()) {
    return `${String(date.getFullYear()).padStart(4, '0')}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}
export function zoneParams(day) {
    return { timeZoneId: timezone(), timezoneOffset: -new Date(day + 'T12:00:00').getTimezoneOffset() / 60 };
}
export function dayName(day) {
    return shortDay.format(new Date(day + 'T12:00:00'));
}
export const parseTime = (value) => Date.parse(String(value).replace(/(\.\d{3})\d+(?=Z|[+-])/, '$1'));
export const id = (s) =>
    String(s || '')
        .replaceAll('-', '')
        .toLowerCase();
function pad(n) {
    return String(n).padStart(2, '0');
}
export const sum = (values) => values.reduce((s, n) => s + n, 0);
export const scaleMax = (vals) => vals.reduce((v, n) => Math.max(n, v), 0);
export const nfmt = (n) => Number(n).toLocaleString();
export const secs = (t) => Math.max(0, Math.floor((Number(t) || 0) / 10000000));
export function duration(value, precise = false) {
    const n = Math.max(0, Math.round(Number(value) || 0));
    const h = Math.floor(n / 3600),
        m = Math.floor(n / 60) % 60,
        s = n % 60;
    return [h && `${h}h`, m && `${m}m`, ((!h && !m) || (precise && s)) && `${s}s`].filter(Boolean).join(' ');
}
export function position(n) {
    return (n >= 3600 ? `${Math.floor(n / 3600)}:` : '') + `${pad(Math.floor(n / 60) % 60)}:${pad(n % 60)}`;
}
export function ago(t, now) {
    const mins = Math.max(0, Math.floor((now - t) / 60000));
    if (mins < 1) return 'Just now';
    if (mins < 60) return `${mins}m ago`;
    if (mins < 1440) return `${Math.floor(mins / 60)}h ${mins % 60}m ago`;
    return `${shortDay.format(t)}, ${shortTime.format(t)}`;
}
export function el(tag, cls, ...children) {
    const item = document.createElement(tag);
    if (cls) item.className = cls;
    for (const child of children) {
        if (child !== undefined && child !== null && child !== false) item.append(child);
    }
    return item;
}
export const div = (c, ...v) => el('div', c, ...v);
export const text = (c, ...v) => el('span', c, ...v);
export function button(cls, label, run, description) {
    const b = el('button', cls, label);
    b.type = 'button';
    if (run) b.addEventListener('click', run);
    if (description) {
        b.setAttribute('aria-label', description);
        b.title = description;
    }
    return b;
}
export function select(name, options, value) {
    const s = el('select', '');
    s.setAttribute('aria-label', name);
    for (const [v, label] of options) s.add(new Option(label, String(v)));
    s.value = String(value);
    return s;
}
export const field = (name, input) => el('label', 'ar-field', text('', name), input);
export const empty = (message = 'No plays in this period.') => div('ar-empty', message);
export const metric = (title, v) => div('', text('ar-dim', title), el('strong', '', v));
export const summary = (...v) => div('ar-summary', ...v);
export function setProgress(element, fraction) {
    const fill = text('');
    fill.style.width = `${100 * Math.max(0, Math.min(fraction, 1))}%`;
    element.append(fill);
    return element;
}

// Jellyfin supplies authentication through its normal ApiClient. No session
// credentials, activity data, report filters or account IDs go in local storage.
export function get(path, params = {}) {
    const api = window.ApiClient;
    return api.ajax({
        type: 'GET',
        url: api.getUrl(path, { ...params, stamp: Date.now() }),
        dataType: 'json',
        timeout: 15000
    });
}
export const report = (path, params) => get('user_usage_stats/' + path, params);
