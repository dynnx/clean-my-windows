/* My Activity (brief 2): the bottom sidebar utility that replaced the Recommendations popover. One page, two parts:
   Recommendations (the fixed rules checked on this PC, as cards with a 3D badge and a white button that opens the
   module) and History (every run Clean My Windows made, newest first, with what it changed and Undo). Same journal as
   Settings › Undo history (extras.js S.history / S.undoRun). Mirrors src/Spruce.App/Pages/ActivityPage.cs over
   ActivityViewModel. Grid-page header and cards as My Tools. Demo data; nothing runs. */
(function () {
'use strict';
const S = window.S;
if (!S || !S.register) return;

const DAY = 86400000;
let root = null, query = '';
const open = new Set();

function when(w) {
  const day0 = new Date(S.now()); day0.setHours(0, 0, 0, 0);
  const d = new Date(w), t = d.toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' });
  if (w >= day0.getTime()) return 'Today, ' + t;
  if (w >= day0.getTime() - DAY) return 'Yesterday, ' + t;
  if (w >= day0.getTime() - 6 * DAY) return d.toLocaleDateString('en-US', { weekday: 'long' }) + ', ' + t;
  return d.toLocaleDateString('en-US', { month: 'short', day: 'numeric' }) + ', ' + t;
}

function render() {
  root.innerHTML = '';
  const el = S.h(`<div class="gp act-gp"><div class="gp-head"><div class="gp-ht"><h1>My Activity</h1><p>Everything Clean My Windows changed, with undo, and what it suggests next.</p></div></div><div class="gp-scroll" data-scroll></div></div>`);
  const search = S.h(`<label class="gp-search">${S.icon('M10.5 4a6.5 6.5 0 1 0 0 13a6.5 6.5 0 1 0 0-13z M15.3 15.3L20 20')}<input type="text" spellcheck="false" placeholder="Search..." aria-label="Search activity"><button type="button" class="x" aria-label="Clear">${S.icon('x')}</button></label>`);
  const inp = search.querySelector('input'); inp.value = query; search.classList.toggle('has', !!query);
  const setQ = v => { query = v; inp.value = v; search.classList.toggle('has', !!v); paint(); };
  inp.addEventListener('input', () => setQ(inp.value));
  inp.addEventListener('keydown', e => { if (e.key === 'Escape' && inp.value) { e.stopPropagation(); setQ(''); } });
  search.querySelector('.x').addEventListener('click', e => { e.preventDefault(); setQ(''); inp.focus(); });
  el.querySelector('.gp-head').appendChild(search);
  root.appendChild(el);
  const scroll = el.querySelector('.gp-scroll');

  function paint() {
    const q = query.trim().toLowerCase();
    const hit = t => !q || t.toLowerCase().includes(q);
    scroll.innerHTML = '';
    const recs = (S.recommendations || []).filter(r => hit(r.title + ' ' + r.sub + ' ' + ((S.module(r.mod) || {}).name || '')));
    const runs = (S.history ? S.history() : []).filter(r => hit(r.title + ' ' + r.summary + ' ' + (r.changes || []).map(c => c.join(' ')).join(' ')));

    scroll.appendChild(S.h(`<div class="gp-sec">Recommendations<em>${recs.length}</em></div>`));
    if (recs.length) {
      const g = S.h('<div class="gp-grid"></div>');
      recs.forEach(r => {
        const m = S.module(r.mod) || S.modules[0];
        const c = S.h(`<div class="gc act-rec"><div class="gc-top">${S.badge3d(r.icon, S.modHue(r.mod), { size: 36, cls: 'gc-b3' })}</div><h3>${S.esc(r.title)}</h3><p>${S.esc(r.sub)}</p>
          <div class="gc-foot"><span class="gc-meta">${S.esc(m.name)}</span><button type="button" class="gc-btn">${S.esc(r.act)}</button></div></div>`);
        c.querySelector('.gc-btn').addEventListener('click', () => { S.sfx.tock(); S.go(r.mod, r.sub2); });
        g.appendChild(c);
      });
      scroll.appendChild(g);
    } else scroll.appendChild(S.h(`<div class="gp-empty"><b>No recommendations match “${S.esc(query)}”</b>Try another word.</div>`));
    scroll.appendChild(S.h('<p class="act-note">Suggestions come from fixed rules checked on this PC. Nothing is sent anywhere.</p>'));

    scroll.appendChild(S.h(`<div class="gp-sec">History<em>${runs.length}</em></div>`));
    if (!runs.length) { scroll.appendChild(S.h(`<div class="gp-empty"><b>${q ? `No runs match “${S.esc(query)}”` : 'Nothing has run yet'}</b>${q ? 'Try another word.' : 'Runs show up here with every change they made.'}</div>`)); return; }
    const rp = runs.find(r => !r.undone);
    const list = S.h('<div class="act-list"></div>');
    if (rp && !q) list.appendChild(S.h(`<div class="act-rp">${S.badge3d('shield', '#22C55E', { size: 26 })}<span class="act-rpt"><b>Restore point</b> made before ${S.esc(rp.title)}, ${S.esc(when(rp.when))}</span><em>Windows keeps one a day</em></div>`));
    runs.forEach(r => {
      const m = S.module(r.module) || S.modules[0];
      const row = S.h(`<div class="act-run${r.undone ? ' undone' : ''}${open.has(r.id) ? ' open' : ''}"><div class="act-h">${S.badge3d(m.id === 'installer' ? 'download' : m.id, S.modHue(m.id), { size: 32 })}
        <div class="act-t"><b>${S.esc(r.title)}</b><span>${S.esc(when(r.when))} · ${S.esc(r.summary)}</span></div>
        <button type="button" class="gc-btn act-undo">${r.undone ? 'Undone' : 'Undo'}</button><button type="button" class="act-exp" aria-label="Show changes" aria-expanded="${open.has(r.id)}">${S.icon('chevD')}</button></div>
        <ul>${(r.changes || []).map(ch => `<li><span>${S.esc(ch[0])}</span><span>${S.esc(ch[1] || '')}</span></li>`).join('')}</ul></div>`);
      const btn = row.querySelector('.act-undo');
      btn.disabled = !!r.undone;
      btn.addEventListener('click', () => {
        if (r.undone || !S.undoRun) return;
        btn.disabled = true; btn.textContent = 'Undoing…';
        S.undoRun(r.id).then(ok => { if (!ok || !root) return; row.classList.add('undone'); btn.textContent = 'Undone'; });
      });
      row.querySelector('.act-exp').addEventListener('click', e => { const o = row.classList.toggle('open'); o ? open.add(r.id) : open.delete(r.id); e.currentTarget.setAttribute('aria-expanded', o); S.sfx.tock(); });
      list.appendChild(row);
    });
    scroll.appendChild(list);
  }
  paint();
}

S.register('activity', {
  mount(r) { root = r; render(); },
  unmount() { root = null; }
});
})();
