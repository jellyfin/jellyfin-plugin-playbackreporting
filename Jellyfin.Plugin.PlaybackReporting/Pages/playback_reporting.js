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
    clock,
    div,
    el,
    empty,
    field,
    localDate,
    nfmt,
    duration,
    report,
    select,
    tabs,
    text,
    zoneParams
} from './configurationpage?name=report_ui.js';
import { renderUsers, users } from './configurationpage?name=report_users.js';
import { groups, donut, histogram, playback, usage } from './configurationpage?name=report_charts.js';

function setup(root, index) {
    const date = el('input', '');
    date.type = 'date';
    date.max = '9999-12-30';
    date.value = localDate();
    date.setAttribute('aria-label', 'End date');
    const weekOptions = Array.from({ length: 12 }, (_, n) => [n + 1, n + 1]);
    // PlayActivity returns one point per calendar day. Keep the daily picker bounded.
    if (index !== 1) weekOptions.push([-1, 'All']);
    const weeks = select('Weeks', weekOptions, 4);
    const type = select(
        'Show',
        [
            ['count', 'Plays'],
            ['time', 'Watch time']
        ],
        'count'
    );
    const group = select(
        'Group by',
        groups.map((a, n) => [n, a[1]]),
        0
    );
    const filters = div('ar-controls', field('End date', date), field('Weeks', weeks));
    if (index === 1) filters.append(field('Show', type));
    if (index === 2) filters.append(field('Group by', group));
    const media = div('ar-types');
    media.setAttribute('role', 'group');
    media.setAttribute('aria-label', 'Media type');
    const today = button('ar-today', 'Today', () => {
        date.value = localDate();
        date.dispatchEvent(new Event('change', { bubbles: true }));
    });
    const status = text('ar-status', 'Loading…');
    status.setAttribute('role', 'status');
    const refresh = button('ar-refresh', '↻', null, 'Refresh report');
    const body = div('ar-body');
    const notice = div('ar-error');
    notice.setAttribute('role', 'alert');
    const bar = div('ar-bar', el('h2', '', tabs[index][2]), div('ar-actions', today, refresh));
    const top = div('ar-top', bar, status, filters, media);
    root.replaceChildren(top, notice, body);
    return { date, weeks, type, group, media, today, status, refresh, body, notice, top };
}
export default function Reports(view, params) {
    const name = params.name;
    const index = tabs.findIndex(([key]) => key === name);
    const root = view.querySelector('.content-primary');
    if (!root || index < 0 || index >= 5) return;
    const styles = el('link', '');
    styles.rel = 'stylesheet';
    styles.href = window.ApiClient.getUrl('web/ConfigurationPage', { name: 'playback_reporting.css' });
    view.prepend(styles);
    const nav = () => tabs.map(([key, title]) => ({ href: 'configurationpage?name=' + key, name: title }));
    root.classList.add('ar-reports');
    root.dataset.report = name;
    const ui = setup(root, index);
    const state = { open: new Set(), expanded: new Set(), reload: () => load(true) };
    let visible = false;
    let following = true;
    let busy = false;
    let timer;
    let epoch = 0;
    let cached = '';
    let fresh = '';
    let lastTypes = '';
    let typesAt = 0;
    const relevant = () => visible && view.isConnected && !document.hidden && !view.classList.contains('hide');
    const header = document.querySelector('.dashboard-appBar');
    const updateHeader = () => root.style.setProperty('--ar-top', `${header?.offsetHeight || 0}px`);
    const observer = header && typeof ResizeObserver !== 'undefined' ? new ResizeObserver(updateHeader) : null;
    function updateTypes(types) {
        const sig = JSON.stringify(types);
        if (sig === lastTypes) return;
        const disabled = new Set([...ui.media.querySelectorAll('input:not(:checked)')].map((n) => n.value));
        lastTypes = sig;
        ui.media.replaceChildren(
            ...types.map((type) => {
                const item = el('input', '');
                item.type = 'checkbox';
                item.value = type;
                item.checked = !disabled.has(type);
                return el('label', '', item, text('', type));
            })
        );
    }
    async function load(force = false) {
        if (!view.isConnected || view.classList.contains('hide')) {
            hide();
            return;
        }
        if (!relevant() || (!force && (busy || !following))) return;
        // Ignore stale responses when the user changes filters or leaves the view.
        const run = ++epoch;
        const current = () => run === epoch && relevant();
        const today = localDate();
        if (following && ui.date.value !== today) {
            ui.date.value = today;
            delete state.day;
            state.open.clear();
        }
        const endDate = ui.date.value;
        ui.today.hidden = following;
        if (!endDate || !ui.date.validity.valid) {
            ui.notice.textContent = 'Select a valid end date.';
            ui.status.textContent = '';
            ui.refresh.removeAttribute('aria-busy');
            busy = false;
            return;
        }
        const days = Number(ui.weeks.value) === -1 ? 18250 : Number(ui.weeks.value) * 7;

        const q = { endDate, ...zoneParams(endDate), days };
        busy = true;
        ui.refresh.setAttribute('aria-busy', 'true');
        try {
            const filtered = index === 1 || index === 3 || index === 4;
            if (filtered && Date.now() - typesAt >= 25000) {
                const types = await report('type_filter_list');
                if (!current()) return;
                updateTypes(types);
                typesAt = Date.now();
            }
            const filter = [...ui.media.querySelectorAll('input:checked')].map((n) => n.value).join(',');
            if (filtered) q.filter = filter;
            const group = Number(ui.group.value),
                dataType = ui.type.value;
            let raw;
            if (filtered && !filter) raw = null;
            else if (index === 0) raw = await users(q, following);
            else if (index === 1) raw = await report('PlayActivity', { ...q, dataType });
            else if (index === 2) raw = await report(groups[group][0], q);
            else if (index === 3) raw = await report('HourlyReport', q);
            else raw = await report('DurationHistogramReport', q);
            if (!current()) return;
            const sig = index === 0 ? null : JSON.stringify([q, group, dataType, raw]);
            if (index === 0 || sig !== cached || force || (index === 1 && state.open.size)) {
                let content;
                if (!raw) content = empty(lastTypes === '[]' ? 'No recorded media types.' : 'Select a media type.');
                else if (index === 0) content = renderUsers(raw, following, state.expanded);
                else if (index === 1) content = playback(raw, dataType === 'time', state, filter, relevant);
                else if (index === 2)
                    content = div(
                        'ar-columns2',
                        donut('Plays', raw, 'count', nfmt),
                        donut('Watch time', raw, 'time', duration)
                    );
                else if (index === 3) content = usage(raw, state);
                else content = histogram(raw, state);
                // Keep keyboard focus on the same chart control across refreshes.
                const selector = 'button, select, summary';
                const focused = ui.body.contains(document.activeElement)
                    ? [...ui.body.querySelectorAll(selector)].indexOf(document.activeElement)
                    : -1;
                ui.body.replaceChildren(content);
                cached = sig;
                if (focused >= 0) ui.body.querySelectorAll(selector)[focused]?.focus({ preventScroll: true });
            }
            fresh = clock.format(new Date());
            ui.status.textContent = `Updated ${fresh}` + (following ? ' · every 30s' : '');
            ui.status.classList.toggle('ar-live', following);
            ui.notice.textContent = '';
            root.dataset.updated = String(Date.now());
        } catch {
            if (!current()) return;
            ui.status.classList.remove('ar-live');
            ui.status.textContent = fresh ? 'Last updated ' + fresh : 'Not updated';
            ui.notice.textContent = 'Could not refresh the report. Check your connection and tap refresh.';
        } finally {
            if (run === epoch) {
                busy = false;
                ui.refresh.removeAttribute('aria-busy');
            }
        }
    }
    function cancel() {
        epoch++;
        busy = false;
        clearInterval(timer);
        ui.refresh.removeAttribute('aria-busy');
    }
    function resume() {
        cancel();
        if (!visible || document.hidden) return;
        // Jellyfin may be restoring a previously hidden view on this frame.
        const generation = epoch;
        queueMicrotask(() => {
            if (generation !== epoch || !relevant()) return;
            load(true);
            timer = setInterval(() => load(), 30000);
        });
    }
    ui.top.addEventListener('change', (e) => {
        if (e.target === ui.date) following = ui.date.value === localDate();
        state.open.clear();
        delete state.day;
        cached = '';
        fresh = '';
        delete root.dataset.updated;
        ui.body.replaceChildren();
        ui.status.textContent = 'Loading…';
        ui.status.classList.remove('ar-live');
        ui.notice.textContent = '';
        load(true);
    });
    ui.refresh.addEventListener('click', () => {
        if (!busy) {
            typesAt = 0;
            load(true);
        }
    });
    view.addEventListener('viewshow', () => {
        window.LibraryMenu.setTabs(index === 0 ? 'user_report' : 'playback_reporting', index, nav);
        visible = true;
        updateHeader();
        if (header) observer?.observe(header);
        document.addEventListener('visibilitychange', resume);
        window.addEventListener('pageshow', resume);
        window.addEventListener('pagehide', cancel);
        resume();
    });
    function hide() {
        visible = false;
        cancel();
        observer?.disconnect();
        document.removeEventListener('visibilitychange', resume);
        window.removeEventListener('pageshow', resume);
        window.removeEventListener('pagehide', cancel);
    }
    view.addEventListener('viewbeforehide', hide);
    view.addEventListener('viewhide', hide);
    view.addEventListener('viewdestroy', hide);
}
