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
    ago,
    clock,
    div,
    duration,
    el,
    empty,
    get,
    id,
    metric,
    nfmt,
    parseTime,
    position,
    report,
    secs,
    setProgress,
    shortDay,
    shortTime,
    sum,
    summary,
    text
} from './configurationpage?name=report_ui.js';
import { jobFacts, pipeline, streamPanel } from './configurationpage?name=report_streams.js';
const optional = (promise) => promise.catch(() => null);
function titleFor(item) {
    const no =
        item.IndexNumber && item.ParentIndexNumber != null ? `S${item.ParentIndexNumber} E${item.IndexNumber}` : '';
    return [item.SeriesName, no, item.Name].filter(Boolean).join(' · ') || 'Playback';
}
function stoppedAt(events, user, started, item) {
    // Legacy rows were timestamped when the 20-second qualification timer fired.
    // Show a stop only when an actual matching start and stop are available.
    if (!item) return null;
    const relevant = events.filter(
        (e) => id(e.UserId) === user && id(e.ItemId) === id(item) && /^(Video|Audio)Playback(Stopped)?$/.test(e.Type)
    );
    const match =
        relevant.find((e) => !e.Type.endsWith('Stopped') && Math.abs(started - parseTime(e.Date)) < 3000) ??
        relevant.find((e) => !e.Type.endsWith('Stopped') && Math.abs(started - parseTime(e.Date) - 20000) < 5000);
    if (!match) return null;
    const next = relevant
        .filter((e) => parseTime(e.Date) > parseTime(match.Date))
        .sort((a, b) => parseTime(a.Date) - parseTime(b.Date))[0];
    return next?.Type === match.Type + 'Stopped' ? parseTime(next.Date) : null;
}
export async function users(q, live) {
    const [data, profiles, sessions, history] = await Promise.all([
        report('user_activity', q),
        live ? report('user_list') : [],
        live ? optional(get('Sessions', { activeWithinSeconds: 150 })) : [],
        live
            ? optional(
                  get('System/ActivityLog/Entries', {
                      hasUserId: true,
                      minDate: new Date(Date.now() - 86400000).toISOString(),
                      limit: 128
                  })
              )
            : null
    ]);
    const allowed = new Map(profiles.filter((x) => !x.in_list).map((x) => [id(x.id), x.name]));
    const ignored = new Set(profiles.filter((x) => x.in_list).map((x) => id(x.id)));
    const facts = await jobFacts((sessions || []).filter((s) => allowed.has(id(s.UserId))));
    const now = Date.now();
    const rows = new Map();
    for (const row of data) {
        const user = id(row.user_id);
        if (ignored.has(user)) continue;
        const start = parseTime(row.latest_date);
        const stop = stoppedAt(history?.Items || [], user, start, row.item_id);
        rows.set(user, {
            user,
            name: row.user_name,
            picture: row.has_image,
            count: row.total_count,
            seconds: row.total_time,
            title: row.item_name,
            device: row.client_name,
            start,
            stop,
            active: []
        });
    }
    for (const s of sessions || []) {
        const user = id(s.UserId);
        const item = s.NowPlayingItem;
        const check = parseTime(s.LastPlaybackCheckIn);
        if (!allowed.has(user) || !item || !Number.isFinite(check) || now - check > 60000 || check - now > 60000)
            continue;
        // Never add a synthetic play to the recorded counters, even on the first check-in.
        if (!rows.has(user)) rows.set(user, { user, name: allowed.get(user), count: 0, seconds: 0, active: [] });
        const r = rows.get(user);
        const key = s.Id + ':' + id(item.Id);
        r.active.push({
            key,
            technical: pipeline(s, facts.get(key)),
            paused: Boolean(s.PlayState?.IsPaused),
            title: titleFor(item),
            device: s.DeviceName || s.Client,
            client: s.Client,
            pos: secs(s.PlayState?.PositionTicks),
            length: secs(item.RunTimeTicks),
            check
        });
    }
    const cards = [...rows.values()];
    const latest = (v) => (v.active.length ? Math.max(...v.active.map((x) => x.check)) : v.stop || v.start);
    cards.sort((a, b) => Number(b.active.length > 0) - Number(a.active.length > 0) || latest(b) - latest(a));
    return { cards, now, missing: live && !sessions };
}
function userCard(row, now, live, expanded) {
    const initial = (row.name || '?').slice(0, 1).toUpperCase();
    const avatar = div('ar-avatar', initial);
    if (row.picture && /^[\da-f]{32}$/.test(row.user)) {
        const image = el('img', '');
        image.alt = '';
        image.width = image.height = 48;
        image.src = window.ApiClient.getUrl(`Users/${row.user}/Images/Primary`, { width: 96 });
        image.addEventListener('error', () => avatar.replaceChildren(initial));
        avatar.replaceChildren(image);
    }
    const info = div('ar-person', avatar, div('', el('strong', '', row.name)));
    const body = div('ar-info');
    if (row.active.length) {
        for (const stream of row.active) {
            const status = stream.paused ? 'Paused' : 'Playing';
            const badge = text('ar-badge ' + (stream.paused ? 'ar-paused' : 'ar-playing'), status);
            const time = position(stream.pos) + (stream.length ? ' / ' + position(stream.length) : '');
            const device = [...new Set([stream.device, stream.client].filter(Boolean))].join(' · ');
            body.append(
                div('ar-now', badge, text('ar-mini', time)),
                div('ar-title', stream.title),
                div('ar-dim', device)
            );
            if (stream.length) body.append(setProgress(div('ar-track'), stream.pos / stream.length));
            body.append(streamPanel(stream, expanded));
        }
    } else {
        const t = row.stop || row.start;
        const when = Number.isFinite(t)
            ? live && now - t < 86400000
                ? ago(t, now)
                : `${shortDay.format(t)}, ${shortTime.format(t)}`
            : 'Unavailable';
        const label = text('ar-ago', row.stop ? 'Stopped' : 'Started');
        const stamp = div('ar-now', label, el('strong', 'ar-ago-time', when));
        if (Number.isFinite(t)) stamp.title = `${shortDay.format(t)}, ${clock.format(t)}`;
        body.append(stamp, div('ar-title', row.title || 'Unknown item'), div('ar-dim', row.device || 'Unknown client'));
    }
    const totals = div('ar-stats', metric('Plays', nfmt(row.count)), metric('Watch time', duration(row.seconds)));
    const card = el('article', 'ar-user', info, body, totals);
    card.dataset.plays = String(row.count);
    card.dataset.seconds = String(row.seconds);
    return card;
}
export function renderUsers({ cards, now, missing }, live, expanded) {
    const active = new Set(cards.flatMap((r) => r.active.map((v) => v.key)));
    for (const key of expanded) if (!active.has(key)) expanded.delete(key);
    const total = sum(cards.map((r) => r.count)),
        seconds = sum(cards.map((r) => r.seconds));
    const list = div('ar-list', ...cards.map((r) => userCard(r, now, live, expanded)));
    return div(
        'ar-report',
        summary(
            metric('Viewers', cards.length),
            metric('Total plays', nfmt(total)),
            metric('Watch time', duration(seconds))
        ),
        missing && div('ar-error', 'Live sessions unavailable. Showing recorded plays.'),
        cards.length ? list : empty()
    );
}
