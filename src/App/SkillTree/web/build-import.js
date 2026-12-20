/*
 * The build importer (Dillon 12-16 21:02 UTC: "I want to build a build importer to import your build directly into the game" / "for that build importer,
 * have the ability to highlight weapon set points and where they're being used"): a window on the Skill tree page. The app reads the build (a Path of
 * Building code, link or file, or a .build) and sends its parts; this page maps its passives to the newest tree's own ids (TreeLogic.fromPob), shows what
 * each of its trees holds - each weapon set's points, and where they go - and makes one .build per ticked tree, which the app writes into the game's
 * BuildPlanner folder.
 * CLAUDE-CHOICE(import-one-file-per-tree): a build with several trees (one per act, say) becomes one .build each, "<name> - <tree's name>", the trees
 * ticked in this window only (all of them ticked at first) | IMPLIES: the game lists them one under another, as his own Act 1 to Act 6 files.
 * CLAUDE-CHOICE(import-newest-tree): passives are matched against the newest tree kept (the game's), whichever tree the page draws | IMPLIES: a passive an
 * older build has and the game no longer does is left out and counted on its card.
 */
(() => {
    'use strict';
    const L = window.TreeLogic, P = window.TreePage;
    const $ = (id) => document.getElementById(id);
    const esc = P.esc, box = $('importer');

    let got = null;          // the build read: { kind: 'pob' | 'build', name, from, cls, asc, level, trees, skillSets, gearSets, obj }
    let rows = [];           // a card per tree: { title, on, skillSet, gearSet, map }
    let model = null, modelTag = null;
    let waiting = null;      // a check run's answer awaited
    const models = new Map(); // tag -> a promise of its model (the newest tree while another one is drawn)

    // ---- opening, closing, what went wrong ------------------------------------------------------------------------------------------------

    $('importOpen').addEventListener('click', open);
    $('impClose').addEventListener('click', close);
    window.addEventListener('keydown', (e) => {
        if (e.key === 'Escape' && !box.hidden) { e.preventDefault(); e.stopImmediatePropagation(); close(); }
    }, true);

    function open() {
        box.hidden = false;
        P.post({ type: 'importList' });
        if (!P.testMode()) $('impPaste').focus();
    }
    function close() { box.hidden = true; ask(null); }

    function say(text, how) {
        const n = $('impNote');
        n.textContent = text || '';
        n.className = 'impNote' + (how ? ' ' + how : '');
        n.hidden = !text;
    }

    /** The question before a file is written over (text null: none). */
    function ask(text) {
        $('impAsk').textContent = text || '';
        $('impAsk').hidden = $('impCancel').hidden = !text;
        $('impGo').textContent = text ? 'Write over' : goWords();
        $('impGo').dataset.over = text ? '1' : '';
    }
    const goWords = () => { const n = rows.filter(r => r.on).length; return n > 1 ? 'Put ' + n + ' builds in the game' : 'Put it in the game'; };

    // ---- where a build comes from -----------------------------------------------------------------------------------------------------------

    function read(text, name) {
        if (!String(text || '').trim()) { say('Paste a code or a link first, or pick a build below.', 'bad'); return; }
        say('Reading the build...');
        ask(null);
        P.post({ type: 'importText', text: String(text), name: name || '' });
    }
    $('impRead').addEventListener('click', () => read($('impPaste').value));
    $('impPaste').addEventListener('keydown', (e) => { if (e.key === 'Enter') { e.preventDefault(); read($('impPaste').value); } });
    // a pasted code or link is read at once
    $('impPaste').addEventListener('paste', () => setTimeout(() => read($('impPaste').value), 0));
    $('impBrowse').addEventListener('click', () => P.post({ type: 'importBrowse' }));
    $('impSaved').addEventListener('change', () => {
        const file = $('impSaved').value;
        $('impSaved').value = '';
        if (file) { say('Reading the build...'); ask(null); P.post({ type: 'importFile', file }); }
    });

    // a file dropped anywhere on the page opens the importer on it
    window.addEventListener('dragover', (e) => { e.preventDefault(); box.classList.add('drop'); });
    window.addEventListener('dragleave', () => box.classList.remove('drop'));
    window.addEventListener('drop', async (e) => {
        e.preventDefault();
        box.classList.remove('drop');
        const file = e.dataTransfer && e.dataTransfer.files && e.dataTransfer.files[0];
        const text = file ? null : e.dataTransfer && e.dataTransfer.getData('text');
        if (!file && !text) return;
        if (box.hidden) open();
        if (file && file.size > 48 * 1024 * 1024) { say(file.name + ' is too big to be a build.', 'bad'); return; }
        read(file ? await file.text() : text, file ? file.name : '');
    });

    if (window.chrome && window.chrome.webview) window.chrome.webview.addEventListener('message', (e) => {
        const m = e.data;
        if (!m || typeof m !== 'object') return;
        if (m.type === 'importList') fillSaved(m.files || []);
        else if (m.type === 'importData') show(m);
        else if (m.type === 'importWritten') written(m);
    });

    function fillSaved(files) {
        const s = $('impSaved');
        s.innerHTML = '';
        s.add(new Option(files.length ? 'Or pick one Path of Building saved on this PC (' + files.length + ')...' : 'Path of Building has no saved builds on this PC', ''));
        for (const f of files) s.add(new Option(f.name, f.file));
        s.disabled = !files.length;
    }

    // ---- the build read ---------------------------------------------------------------------------------------------------------------------

    /** The newest tree's model: the one drawn when it is the newest, else read for itself. */
    async function newestModel() {
        const newest = P.trees()[0];
        if (!newest) return null;
        if (P.drawnTag() === newest.tag) { modelTag = newest.tag; return P.model(); }
        if (!models.has(newest.tag)) models.set(newest.tag, fetch(newest.base + 'data.json').then(r => r.json()).then(L.build));
        try { const m = await models.get(newest.tag); modelTag = newest.tag; return m; }
        catch (err) { models.delete(newest.tag); return null; }
    }

    async function show(m) {
        got = null; rows = [];
        draw();
        if (m.error) { say(m.error, 'bad'); done({ error: m.error }); return; }
        model = await newestModel();
        if (!model) { say('The skill tree is not downloaded yet, so the build\'s passives cannot be matched. Press Check now at the top right first.', 'bad'); done({ error: 'no tree' }); return; }
        try {
            if (m.kind === 'build') {
                const obj = JSON.parse(m.text), b = L.buildOf(obj), read = L.fromBuild(model, obj, P.classIndex());
                if (!b || read.error) { say(read.error || 'That is not a .build file.', 'bad'); done({ error: read.error }); return; }
                got = { kind: 'build', obj, name: read.name || m.name || 'Imported build', from: m.from, level: 0, skillSets: [], gearSets: [] };
                rows = [{ title: got.name, on: true, skillSet: -1, gearSet: -1, tree: null, map: countsOf(read) }];
            } else {
                const b = m.build;
                got = { kind: 'pob', name: m.name, from: m.from, level: b.level, skillSets: b.skillSets || [], gearSets: b.gearSets || [], cls: b.class, asc: b.ascendancy };
                rows = b.trees.map(t => ({ title: t.title, on: true, active: t.active, version: t.version, skillSet: t.skillSet, gearSet: t.gearSet, tree: t, map: L.fromPob(model, t, P.classIndex()) }));
                if (!got.name) got.name = (whoOf(rows.find(r => r.active) || rows[0]) || 'Imported') + ' build';
            }
        } catch (err) { got = null; rows = []; say('The build could not be read: ' + (err && err.message || err), 'bad'); draw(); done({ error: String(err) }); return; }
        say('');
        $('impName').value = got.name;
        draw();
        ask(null);
        done({ ok: true });
    }

    /** A .build's own passives counted as fromPob counts a Path of Building tree's. */
    function countsOf(read) {
        const counts = { main: 0, ws1: 0, ws2: 0, ws3: 0, asc: 0 };
        for (const e of read.entries) {
            const id = typeof e === 'object' ? e.id : e, ws = typeof e === 'object' ? e.weapon_set || 0 : 0, n = model.nodes.get(String(id));
            if (!n || n.raw.isFree) continue;
            if (n.asc) counts.asc++; else if (ws) counts['ws' + ws]++; else counts.main++;
        }
        return { ...read, counts, passives: read.entries };
    }

    /** "Master at Arms" or, with no ascendancy, "Duelist"; "" when the class is not known. */
    function whoOf(row) {
        const c = row && row.map.classIndex !== null && row.map.classIndex !== undefined ? model.classes[row.map.classIndex] : null;
        if (!c) return '';
        const a = row.map.ascId && c.ascendancies.find(x => x.id === row.map.ascId);
        return a && a.name ? a.name : c.name;
    }

    /** The tree as the page would hold it: what the weapon sets' lists are made from. */
    function stateOf(row) {
        if (row.map.classIndex === null || row.map.classIndex === undefined) return null;
        if (!row.state) row.state = L.restore(model, row.map.classIndex, row.map.ascId, row.map.entries);
        return row.state;
    }

    // ---- the cards --------------------------------------------------------------------------------------------------------------------------

    const points = (n) => n + (n === 1 ? ' point' : ' points');

    function draw() {
        const who = $('impWho');
        who.hidden = !got;
        $('impGo').disabled = !rows.some(r => r.on);
        if (!$('impGo').dataset.over) $('impGo').textContent = goWords();
        if (!got) { $('impTrees').innerHTML = ''; return; }
        const lead = rows.find(r => r.active) || rows[0];
        $('impWhoText').textContent = [whoOf(lead) || got.asc || got.cls || 'A build', got.level ? 'level ' + got.level : ''].filter(Boolean).join(', ');
        $('impFrom').textContent = 'from ' + (got.from || 'the paste') + (rows.length > 1 ? ' - ' + rows.length + ' trees' : '');
        $('impTrees').innerHTML = rows.map(card).join('');
    }

    function card(r, i) {
        const c = r.map.counts, sets = [1, 2, 3].filter(k => c['ws' + k] > 0);
        const chip = (cls, text) => '<span class="chip ' + cls + '"><span class="sw ' + cls + '"></span>' + text + '</span>';
        const setChip = (k) => '<button class="chip ws' + k + '" data-light="' + k + '" title="Show it on the tree with weapon set ' + k + '\'s points highlighted"><span class="sw"></span><span>Weapon set ' + k + ': ' + c['ws' + k] + '</span></button>';
        let html = '<div class="impCard' + (r.on ? '' : ' off') + '" data-row="' + i + '"><div class="impTop">'
            + (rows.length > 1 ? '<input type="checkbox" data-tick' + (r.on ? ' checked' : '') + ' title="Put this one in the game">' : '')
            + '<span class="name">' + esc(r.title) + (whoOf(r) ? ' <span class="impLabel">' + esc(whoOf(r)) + '</span>' : '') + '</span>'
            + '<button data-show title="Draw this tree on the page (Ctrl+Z brings yours back)">Show on the tree</button></div>'
            + '<div class="impPoints">' + chip('main', 'Main tree: ' + c.main) + sets.map(setChip).join('') + '<span class="chip">Ascendancy: ' + c.asc + '</span></div>';
        const st = sets.length ? stateOf(r) : null;
        if (st) html += '<details data-where><summary>Where the weapon set points are</summary><div class="impWhat">' + sets.map(k => whereOf(st, k)).join('') + '</div></details>';
        if (got.kind === 'pob') {
            const pick = (what, list, at, name) => list.length === 0 ? '' : '<span>' + name + ' ' + (list.length === 1 ? esc(list[0].title === 'Default' ? '' : '"' + list[0].title + '"')
                : '<select data-pick="' + what + '"><option value="-1">none</option>' + list.map((s, n) => '<option value="' + n + '"' + (n === at ? ' selected' : '') + '>' + esc(s.title) + '</option>').join('') + '</select>') + '</span>';
            const skills = got.skillSets[r.skillSet], gear = got.gearSets[r.gearSet];
            html += '<div class="impSets">' + pick('skills', got.skillSets, r.skillSet, 'Skills') + '<b>' + (skills ? skills.skills.length : 0) + (skills && skills.skills.length === 1 ? ' skill' : ' skills') + '</b>'
                + pick('gear', got.gearSets, r.gearSet, 'Gear') + '<b>' + (gear ? gear.slots.length : 0) + (gear && gear.slots.length === 1 ? ' item' : ' items') + '</b></div>';
            if ((skills && skills.skills.length) || (gear && gear.slots.length))
                html += '<details><summary>The skills and gear it puts in</summary><div class="impWhat">'
                    + (skills ? skills.skills.map(s => '<div><b>' + esc(s.name) + '</b>' + (s.supports.length ? ' - ' + esc(s.supports.map(x => x.name).join(', ')) : '') + '</div>').join('') : '')
                    + (gear ? gear.slots.map(s => '<div>' + esc(s.where) + ': <b>' + esc(s.name) + '</b></div>').join('') : '') + '</div></details>';
            const guessed = r.map.guessed || [];
            if (guessed.length) html += '<div class="impLeft">' + esc(guessed.map(g => (model.nodes.get(g.id).raw.name || 'A Weapon Mastery').replace(/^Weapon Mastery: /, '') + ' on weapon set ' + g.set).join(', '))
                + ': a guess - the build does not say which weapon set each Weapon Mastery is for.</div>';
            html += looseOf(r);
            const left = leftOf(r);
            if (left.length) html += '<div class="impLeft">Not put in: ' + esc(left.join('; ')) + '.</div>';
        } else {
            const n = (L.buildOf(got.obj).skills || []).length;
            html += '<div class="impSets"><b>' + n + (n === 1 ? ' skill' : ' skills') + '</b><span>The file goes in as it is, under the name above.</span></div>';
            html += looseOf(r);
            if (r.map.missing.length) html += '<div class="impLeft">' + r.map.missing.length + ' of its passives are not in the tree ' + esc(modelTag) + ': the game may refuse it.</div>';
        }
        return html + '</div>';
    }

    /**
     * CLAUDE-CHOICE(import-old-tree): passives the newest tree has but no longer links to the build's others are still put in, with their number said on the
     * card | IMPLIES: a build made for an older tree goes in whole and reads as one to redo (his January 2025 build: 107 of 124 on the 1.0 tree).
     */
    function looseOf(r) {
        const st = stateOf(r);
        const n = st ? r.map.entries.filter(e => !st.alloc.has(String(typeof e === 'object' ? e.id : e))).length : 0;
        return n === 0 ? '' : '<div class="impLeft">' + n + ' of its ' + r.map.entries.length + (n === 1 ? ' passives is' : ' passives are') + ' not linked to the rest on the tree ' + esc(modelTag)
            + (r.version ? ' (the build was made for ' + esc(r.version) + ')' : '') + '. ' + (n === 1 ? 'It is' : 'They are') + ' put in, but the build may need its tree redone.</div>';
    }

    /** What of the build is not written for this tree, each with its reason. */
    function leftOf(r) {
        const skills = got.skillSets[r.skillSet], left = [];
        if (r.map.missing.length) left.push(r.map.missing.length + (r.map.missing.length === 1 ? ' passive' : ' passives') + ' the tree ' + modelTag + ' does not have (the build\'s tree is ' + (r.version || 'an older one') + ')');
        return left.concat(skills ? skills.left : []);
    }

    function whereOf(st, k) {
        const list = L.setBranches(model, st, k), mastery = L.masteryOf(model, st, k);
        return '<div class="ws ws' + k + '"><span class="sw"></span> Weapon set ' + k + (mastery ? ' - ' + esc(L.viewIn(model, st, mastery).name) : '') + '</div>'
            + list.map(b => '<div>' + points(b.points) + (b.from && b.from.name !== 'Attribute' ? ' from ' + esc(b.from.name) : '') + ': ' + (b.notables.length ? '<b>' + esc(b.notables.map(x => x.name).join(', ')) + '</b>' + (b.small.length ? ', ' : '') : '') + esc(b.small.join(', ')) + '</div>').join('');
    }

    $('impTrees').addEventListener('click', (e) => {
        const el = e.target.closest('[data-row]'), r = el && rows[+el.dataset.row];
        if (!r) return;
        const light = e.target.closest('[data-light]');
        if (light) showOnTree(r, +light.dataset.light);
        else if (e.target.closest('[data-show]')) showOnTree(r, null);
    });
    $('impTrees').addEventListener('change', (e) => {
        const el = e.target.closest('[data-row]'), r = el && rows[+el.dataset.row];
        if (!r) return;
        if (e.target.matches('[data-tick]')) r.on = e.target.checked;
        else if (e.target.dataset.pick === 'skills') r.skillSet = +e.target.value;
        else if (e.target.dataset.pick === 'gear') r.gearSet = +e.target.value;
        ask(null);
        draw();
    });
    $('impName').addEventListener('input', () => ask(null));

    /** The tree drawn on the page (the newest tree first), its weapon set highlighted when one was asked for; the importer closes, the build stays read. */
    async function showOnTree(r, light) {
        const ok = await P.showTree(modelTag);
        if (!ok) { say('The tree ' + modelTag + ' could not be drawn.', 'bad'); return; }
        P.unlit();
        if (!P.show(fileName(r), makeFile(r))) { say('This tree could not be shown: its class is not one the tree ' + modelTag + ' has.', 'bad'); return; }
        close();
        if (light !== null) P.highlight(light);
    }

    // ---- into the game ----------------------------------------------------------------------------------------------------------------------

    /** The name a tree's .build gets: the build's, with the tree's own after it when there are several. */
    const nameOf = (r) => { const base = $('impName').value.trim() || got.name; return rows.length > 1 ? base + ' - ' + r.title.replace(/\s*\{[^}]*\}\s*$/, '') : base; };
    const fileName = (r) => nameOf(r) + '.build';

    /** The .build object: GGG's fields in GGG's order. */
    function makeFile(r) {
        if (got.kind === 'build') {
            const b = JSON.parse(JSON.stringify(L.buildOf(got.obj)));
            return { ...b, name: nameOf(r) };
        }
        const skills = (got.skillSets[r.skillSet] || { skills: [] }).skills.map(s => {
            const k = { id: s.id };
            if (s.note) k.additional_text = s.note;
            if (s.supports.length) k.support_skills = s.supports.map(x => (x.note ? { id: x.id, additional_text: x.note } : { id: x.id }));
            return k;
        });
        const slots = (got.gearSets[r.gearSet] || { slots: [] }).slots.map(s => ({ inventory_id: s.id, slot_x: s.x, slot_y: 0, additional_text: s.text }));
        return L.importFile(nameOf(r), r.map.ascId, r.map.passives, skills, slots);
    }

    $('impGo').addEventListener('click', () => {
        const over = $('impGo').dataset.over === '1', on = rows.filter(r => r.on);
        if (!got || !on.length) return;
        const names = new Set();
        const files = on.map(r => {
            let name = nameOf(r);
            for (let n = 2; names.has(name.toLowerCase()); n++) name = nameOf(r) + ' ' + n; // two trees of one name
            names.add(name.toLowerCase());
            return { name, text: JSON.stringify({ ...makeFile(r), name }) };
        });
        P.post({ type: 'importWrite', files, overwrite: over });
    });
    $('impCancel').addEventListener('click', () => { ask(null); say('Nothing was written.'); });

    function written(m) {
        if (m.exists && m.exists.length) {
            say('');
            ask((m.exists.length === 1 ? m.exists[0] + ' is' : m.exists.join(', ') + ' are') + ' already in the game\'s build folder. Write over ' + (m.exists.length === 1 ? 'it' : 'them') + '?');
            done({ exists: m.exists });
            return;
        }
        ask(null);
        if (m.ok) say((m.files.length === 1 ? m.files[0] + ' is' : m.files.length + ' builds are') + ' in the game\'s build folder: open the Build Planner in the game to load ' + (m.files.length === 1 ? 'it' : 'them') + '.', 'good');
        else say('Not put in: ' + (m.error || 'the app could not write it') + (m.files && m.files.length ? ' (written before that: ' + m.files.join(', ') + ')' : ''), 'bad');
        done({ ok: !!m.ok, files: m.files, error: m.error });
    }

    // ---- Claude's check runs only (tree.js runCheck passes these on in test mode) ----------------------------------------------------------

    function done(x) { if (waiting) { const w = waiting; waiting = null; w(x); } }
    const answer = (start) => new Promise(r => { waiting = r; start(); setTimeout(() => { if (waiting === r) { waiting = null; r({ timeout: true }); } }, 20000); });
    const summary = () => ({ open: !box.hidden, who: $('impWhoText').textContent, from: $('impFrom').textContent, name: $('impName').value, note: $('impNote').hidden ? '' : $('impNote').textContent,
        ask: $('impAsk').hidden ? '' : $('impAsk').textContent, go: $('impGo').textContent, goOff: $('impGo').disabled,
        cards: rows.map(r => ({ title: r.title, on: r.on, ...r.map.counts, missing: r.map.missing.length, loose: looseOf(r).replace(/<[^>]*>/g, ''), skills: ((got.skillSets[r.skillSet] || {}).skills || []).length, gear: ((got.gearSets[r.gearSet] || {}).slots || []).length })) });
    window.TreeImportCheck = async (a) => {
        let result = null;
        if (a.open) { open(); await new Promise(r => setTimeout(r, 300)); }
        if (a.text) { $('impPaste').value = a.text.slice(0, 200); result = await answer(() => read(a.text, a.name)); }
        if (a.file) result = await answer(() => P.post({ type: 'importFile', file: a.file }));
        if (a.name !== undefined && !a.text) { $('impName').value = a.name; $('impName').dispatchEvent(new Event('input')); }
        if (a.untick !== undefined) { const t = box.querySelectorAll('[data-tick]')[a.untick]; if (t) t.click(); }
        if (a.details) for (const d of box.querySelectorAll('details')) d.open = true;
        if (a.go) result = await answer(() => $('impGo').click());
        if (a.cancel) $('impCancel').click();
        if (a.light !== undefined) { const b = box.querySelector('[data-row="' + (a.row || 0) + '"] [data-light="' + a.light + '"]'); if (b) b.click(); await new Promise(r => setTimeout(r, 400)); }
        if (a.show) { box.querySelector('[data-row="' + (a.row || 0) + '"] [data-show]').click(); await new Promise(r => setTimeout(r, 400)); }
        if (a.close) close();
        return { ...summary(), result, saved: [...$('impSaved').options].map(o => o.textContent) };
    };
})();
