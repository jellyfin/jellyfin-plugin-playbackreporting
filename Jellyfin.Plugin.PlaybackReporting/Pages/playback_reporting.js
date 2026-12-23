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
    field,
    localDate,
    select,
    tabs,
    text,
    zoneParams
} from './configurationpage?name=report_ui.js';
import { renderUsers, users } from './configurationpage?name=report_users.js';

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
    const filters = div('ar-controls', field('End date', date), field('Weeks', weeks));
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
    const top = div('ar-top', bar, status, filters);
    root.replaceChildren(top, notice, body);
    return { date, weeks, today, status, refresh, body, notice, top };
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
    let visible = false;
    let following = true;
    let busy = false;
    let timer;
    let epoch = 0;
    let fresh = '';
    const relevant = () => visible && view.isConnected && !document.hidden && !view.classList.contains('hide');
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
            const data = await users(q, following);
            if (!current()) return;
            ui.body.replaceChildren(renderUsers(data, following));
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
            load(true);
        }
    });
    view.addEventListener('viewshow', () => {
        window.LibraryMenu.setTabs(index === 0 ? 'user_report' : 'playback_reporting', index, nav);
        visible = true;
        document.addEventListener('visibilitychange', resume);
        window.addEventListener('pageshow', resume);
        window.addEventListener('pagehide', cancel);
        resume();
    });
    function hide() {
        visible = false;
        cancel();
        document.removeEventListener('visibilitychange', resume);
        window.removeEventListener('pageshow', resume);
        window.removeEventListener('pagehide', cancel);
    }
    view.addEventListener('viewbeforehide', hide);
    view.addEventListener('viewhide', hide);
    view.addEventListener('viewdestroy', hide);
}
