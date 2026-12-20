/*
 * The Skill tree page (T94): GGG's passive tree drawn on a canvas - pan (drag), zoom (wheel, around the pointer), the node icons and frames from
 * GGG's sprite sheets, hover for a node's lines and its cost, click to allocate the path / remove a node and what hangs on it, the class and
 * ascendancy pickers, the level and points at the top, search; round 20: Ctrl+Z / Ctrl+Y (T105), .build files loaded and saved (T106), the class
 * from the game's log (T107), weapon sets on the mouse (T108), the quest and weapon-set points from the log (T109). The app
 * (CompendiumView.SkillTree.cs) talks to it by messages: it sends the tree to draw (its folder on https://tree-data.poe2pt/), the level, class and
 * points from the game's log, the saved builds and the .build files; the page sends the build to keep and the .build to write.
 *
 * Parts of this file are ported from Path of Building Community (PoE2), MIT licence - Copyright (c) 2016 David Gowor; the notice in full is at
 * the top of tree-logic.js. Ported: the frame per node kind and state (TreeData nodeOverlay: unalloc / path / alloc), the node sizes
 * (PassiveTree.lua GetNodeTargetSize), the arcs (PassiveTree.lua BuildConnector: an arc on the edge's orbit, the shorter way round; a same-orbit
 * link with no orbit given circles its group's centre), which links are not drawn (to a class start, between the tree and an ascendancy, to a
 * mastery), the connector states (PassiveTreeView.lua getState: Active when both ends are allocated, Intermediate on the hover's path).
 */
(() => {
    'use strict';
    const L = window.TreeLogic;
    const webview = window.chrome && window.chrome.webview;
    const post = (message) => { if (webview) webview.postMessage(message); };
    const $ = (id) => document.getElementById(id);

    const canvas = $('tree');
    const ctx = canvas.getContext('2d', { alpha: false });
    const tip = $('tip');

    // The theme's colours (tree.css mirrors Tokens.xaml).
    const C = {
        canvas: '#0B0C10', surface: '#15161B', raised: '#1D1F26', text: '#ECEDF2', muted: '#9A9DAB', faint: '#62656F',
        indigo: '#6F7CFF', violet: '#A87BFF', teal: '#4FB8C9', gold: '#E0B45A', amber: '#E7C55B', red: '#F2716B',
        edge: '#3B3E4A', edgeFaded: '#23252D', dot: '#5A5E6C', dotFaded: '#2E3038',
        // CLAUDE-CHOICE(tree-weapon-set-colours): weapon set 1 is the theme's indigo, weapon set 2 its green (VerdictBetter / Live) - PoB's red and
        // green, but red here already means "removed" | IMPLIES: allocated main-tree nodes stay gold; the legend in the tree's corner names both.
        // CLAUDE-CHOICE(tree-third-set-colour): weapon set 3 (Dillon 12-16 21:02 UTC: "It needs to be able to handle a third weapon set") is the theme's
        // rare-item yellow (RarityRare #FFFF77) - of the theme's own colours the one furthest from the allocated gold and the other two sets (OKLab
        // x100: gold 20, set 1 48, set 2 22) | IMPLIES: a rare item's colour means a weapon set on this page only.
        ws1: '#6F7CFF', ws2: '#4ADE9A', ws3: '#FFFF77',
        // CLAUDE-CHOICE(tree-tray-lit-colour): the nodes behind a hovered tray headline or line are ringed in the theme's Mod blue - the colour the
        // tray's lines are written in; gold, amber, teal, violet, orange, indigo, green and red already mean something on the tree | IMPLIES: a
        // guaranteed node's ring is solid, a conditional one's dashed.
        mod: '#9FD3F2',
        // CLAUDE-CHOICE(tree-changes-colours): T116's inking - New is the theme's violet, Changed its orange (RarityUnique #C8743A); the theme's amber
        // is nearly the allocated gold, so it is not used | IMPLIES: the legend names both while Show changes is on.
        fresh: '#A87BFF', changed: '#C8743A',
    };

    // The node sizes in tree units: a sprite's size in its sheet divided by the sheet's scale (GGG's sheets say "scale": "0.5" - each picture is half
    // its size on the tree). These are the same sizes for when a sheet is missing (dots, hit testing).
    // CLAUDE-CHOICE(tree-node-sizes): GGG's own sizes (a small node's frame 102 units, a notable's 152, a keystone's 218), not PoB's smaller ones
    // (54 / 80 / 120, made for its own frame art) | IMPLIES: the nodes read as large as in the game's tree; neighbours on the tightest orbits touch.
    const SIZE = {
        small: { frame: 102, icon: 68 }, notable: { frame: 152, icon: 98 }, keystone: { frame: 218, icon: 136 }, socket: { frame: 152, icon: 0 },
        ascSmall: { frame: 160, icon: 68 }, ascNotable: { frame: 206, icon: 98 }, ascStart: { frame: 90, icon: 0 }, classStart: { frame: 0, icon: 0 },
        mastery: { frame: 488, icon: 0 },
    };
    // PoB's nodeOverlay (TreeData/0_5/tree.lua) with GGG's frame names (frame.json): unallocated / on the hover's path / allocated.
    const FRAMES = {
        small: ['PSSkillFrame', 'PSSkillFrameHighlighted', 'PSSkillFrameActive'],
        notable: ['NotableFrameUnallocated', 'NotableFrameCanAllocate', 'NotableFrameAllocated'],
        keystone: ['KeystoneFrameUnallocated', 'KeystoneFrameCanAllocate', 'KeystoneFrameAllocated'],
        socket: ['JewelFrameUnallocated', 'JewelFrameCanAllocate', 'JewelFrameAllocated'],
        ascSmall: ['AscendancyFrameNormalUnallocated', 'AscendancyFrameNormalCanAllocate', 'AscendancyFrameNormalAllocated'],
        ascNotable: ['AscendancyFrameNotableUnallocated', 'AscendancyFrameNotableCanAllocate', 'AscendancyFrameNotableAllocated'],
        oracleSmall: ['OracleFrameUnallocated', 'OracleFrameCanAllocate', 'OracleFrameAllocated'],
        oracleNotable: ['OracleFrameNotableUnallocated', 'OracleFrameNotableCanAllocate', 'OracleFrameNotableAllocated'],
        ascStart: ['AscendancyStartNode', 'AscendancyStartNode', 'AscendancyStartNode'],
    };
    const KIND_TEXT = { small: 'Small passive', notable: 'Notable', keystone: 'Keystone', socket: 'Jewel socket', classStart: 'Class start', ascStart: 'Ascendancy start', mastery: 'Mastery' };

    // The sprite sheets read (assets/<name>.json + .webp).
    const SHEETS = ['skills', 'skills-disabled', 'frame', 'mastery-effect-active', 'mastery-effect-disabled', 'group-background', 'background'];

    let testMode = false;
    let tree = null;          // { tag, base } of the tree drawn
    let data = null, model = null, classes = [];
    let sheets = {};
    let state = null, found = null;
    let drawn = [];           // per node: its size, frames and icon, worked out once per tree
    let baseEdges = [];       // the links at GGG's positions (prepare)
    let edges = [];           // the links drawn for this build (layout)
    let grid = new Map();     // hit test buckets (layout)
    let at = new Map();       // where each node is drawn for this build (layout)
    let shift = null;         // the build's ascendancy's move into the middle (TreeLogic.placement)
    let ascArt = null;        // its art (a frame of background-<class>.webp)
    const artLoading = new Set();
    let artReady = Promise.resolve(); // the art being read for the build's ascendancy (the check waits for it before a picture)
    const CELL = 512;
    let saved = { builds: {}, last: null, weaponSetPoints: 0 };
    let hist = L.history();          // T105: undo / redo
    let buildFile = null;            // T106: the .build loaded or saved last - { file, obj (the whole file, kept for a save), skills }
    let logClass = null;             // T107: the bracket of the log's last level-up line ("Witch", "Blood Mage")
    let handPicked = false;          // T107: he picked a class or ascendancy himself since the log last named one
    let logPoints = { passive: null, weaponSet: null }; // T109: the quest points read from the game's log (null: not known)
    let wsTyped = false;             // T109: the Weapon set points box holds a number he typed (not the log's)
    let hoverWs = 0;                 // T108: the weapon set the hover's path is for (the keys held)
    let foundWs = [null, null, null, null];
    let lit = null;                  // the weapon set highlighted: 1, 2 or 3, 0 for all of them, null for none (highlight)
    let level = null;
    let hover = null, hoverPath = null, hoverRemove = null;
    let pickFor = null;              // 1.0: the node whose versions the pop-up shows (openPicker)
    let matches = new Set();
    let trayLit = new Map(); // T120: id -> 'g' (guaranteed) or 'c' (conditional), the rings drawn while a tray headline or line is hovered
    let view = { scale: 0.03, x: 0, y: 0 };
    let dpr = 1, W = 0, H = 0;
    let frameQueued = false;
    let bounds = { minX: -1, minY: -1, maxX: 1, maxY: 1 };
    let lastDrawMs = 0;
    // T116 (Dillon 12-10 16:06 UTC): "we need a way to shuffle between this 0.5 tree and then the 1.0 tree" / "maybe a checkbox that says like
    // changed, like show changes".
    let trees = [];                  // every tree kept, newest first: { tag, base, label } (the app's 'tree' message)
    let lastInfo = null;             // the app's last 'tree' message (the source line is shown again once a tree is drawn)
    let showChanges = false;         // the Show changes box - never kept: it starts off
    let changeMap = null;            // id -> { kind: 'new' | 'changed', before } against the next older tree, while the box is ticked
    let changeFrom = null;           // that older tree's tag
    let changeMs = 0;
    let changesReady = Promise.resolve(null);
    let verLoad = Promise.resolve(true);
    const olderData = new Map();     // tag -> its data.json (a promise), read once

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // Messages from the app
    // ---------------------------------------------------------------------------------------------------------------------------------------

    if (webview) webview.addEventListener('message', (e) => onMessage(e.data));

    function onMessage(m) {
        if (!m || typeof m !== 'object') return;
        switch (m.type) {
            case 'init':
                testMode = !!m.testMode;
                saved = Object.assign({ builds: {}, last: null, weaponSetPoints: 0 }, m.saved || {});
                $('wsp').value = String(saved.weaponSetPoints || 0);
                if (testMode) installCheck();
                break;
            case 'tree': {
                lastInfo = m;
                trees = Array.isArray(m.trees) ? m.trees.filter(t => t && t.tag && t.base) : (m.tag && m.base ? [{ tag: m.tag, base: m.base, label: m.label }] : []);
                showSource(m);
                const want = wantedTree();
                if (want && (!tree || tree.tag !== want.tag)) loadTree(want.tag, want.base);
                else fillVersions();
                break;
            }
            case 'level':
                level = typeof m.level === 'number' ? m.level : null;
                showPoints();
                break;
            case 'character':
                // T107: a new name in the brackets (he ascended, or plays another character) is a new fact: it is picked even after a hand pick.
                if ((m.cls || null) !== logClass) { logClass = m.cls || null; handPicked = false; }
                applyLogClass();
                break;
            case 'points':
                setLogPoints(m);
                break;
            case 'buildList':
                fillBuildList(m.files || [], !!m.folderFound);
                break;
            case 'gems':
                gemNames = m.names || {};
                renderTray();
                break;
            case 'buildData':
                if (m.error) note('The build ' + (m.file || '') + ' was not read: ' + m.error, true);
                else {
                    let obj = null;
                    try { obj = JSON.parse(m.text); } catch (err) { note('The build ' + m.file + ' was not read: ' + err.message, true); }
                    if (obj) loadBuild(m.file, obj);
                }
                if (buildWait) { const w = buildWait; buildWait = null; w(); }
                break;
            case 'buildSaved':
                onBuildSaved(m);
                break;
            case 'check':
                runCheck(m);
                break;
        }
    }

    /** The source line ("Tree 0.5.2 from GGG, downloaded ...") and, while no tree is drawn, the middle of the page says what is going on. */
    function showSource(m) {
        // T116: the line names the tree drawn (the app's label is the newest's until one is drawn), then what the download is doing.
        const shown = tree && model && trees.find(t => t.tag === tree.tag);
        $('source').textContent = shown ? shown.label + (m.status ? ' - ' + m.status : '') : (m.label || '');
        $('check').disabled = !!m.busy;
        document.body.classList.toggle('notree', !model);
        if (!model) {
            $('empty').hidden = false;
            $('emptyTitle').textContent = m.tag ? 'Loading the tree ' + m.tag : 'No skill tree yet';
            $('emptyText').textContent = m.message || '';
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // Loading a tree
    // ---------------------------------------------------------------------------------------------------------------------------------------

    async function loadTree(tag, base) {
        const t0 = performance.now();
        tree = { tag, base };
        try {
            const json = await (await fetch(base + 'data.json')).json();
            const t1 = performance.now();
            const built = L.build(json);
            const t2 = performance.now();
            const loaded = {};
            await Promise.all(SHEETS.map(async (name) => { loaded[name] = await loadSheet(base, name); }));
            const t3 = performance.now();
            if (!tree || tree.tag !== tag) return false; // a newer tree came meanwhile
            data = json; model = built; sheets = loaded; artLoading.clear();
            classes = L.playableClasses(model);
            // T116: another tree's undo steps name its own nodes, so the list starts again; the changes are worked out again for this tree.
            hist = L.history();
            changeMap = null; changeFrom = null;
            hover = null; hoverPath = null; hoverRemove = null; hideTip();
            prepare();
            fillPickers();
            pickBuild(saved.last && saved.last.cls, saved.last && saved.last.asc);
            applyLogClass(true); // T107: the class the game log names, when it knows it
            $('empty').hidden = true;
            document.body.classList.remove('notree');
            fillVersions();
            if (lastInfo) showSource(lastInfo);
            resize();
            focusClassStart();
            const t4 = performance.now();
            draw();
            const t5 = performance.now();
            post({ type: 'drawn', tag, nodes: model.nodes.size, edges: edges.length, fetchMs: Math.round(t1 - t0), buildMs: Math.round(t2 - t1),
                   sheetsMs: Math.round(t3 - t2), prepareMs: Math.round(t4 - t3), drawMs: Math.round(t5 - t4), totalMs: Math.round(t5 - t0),
                   missingSheets: SHEETS.filter(n => !loaded[n]) });
            if (showChanges) refreshChanges();
            return true;
        } catch (err) {
            $('empty').hidden = false;
            $('emptyTitle').textContent = 'The tree ' + tag + ' could not be read';
            $('emptyText').textContent = String(err && err.message || err);
            post({ type: 'error', text: 'the tree ' + tag + ' could not be read: ' + (err && err.message || err) });
            return false;
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // T116: the tree's version (0.5 / 1.0), and what changed from the older tree
    // ---------------------------------------------------------------------------------------------------------------------------------------

    /**
     * The tree to draw: the one he picked last, while no newer tree has come since; else the newest.
     * CLAUDE-CHOICE(tree-version-pick): his pick (kept in skill-tree.json's "last" with the newest tree then) holds until a newer tree than any he
     * has seen is downloaded, which is then drawn | IMPLIES: Friday's 1.0 tree opens by itself even if he was on 0.5; switching back to 0.5 then
     * holds over restarts.
     */
    function wantedTree() {
        if (!trees.length) return null;
        const last = saved.last || {};
        const picked = last.tree && last.newest === trees[0].tag ? trees.find(t => t.tag === last.tree) : null;
        return picked || trees[0];
    }

    /** The older tree the drawn one is compared with: the next kept after it (newest first), or null. */
    function olderTree() {
        if (!tree) return null;
        const i = trees.findIndex(t => t.tag === tree.tag);
        return i >= 0 && i + 1 < trees.length ? trees[i + 1] : null;
    }

    /** The version picker and the Show changes box: shown once two trees are kept; the box needs an older tree than the one drawn. */
    function fillVersions() {
        const sel = $('ver');
        sel.innerHTML = '';
        for (const t of trees) sel.add(new Option('Tree ' + t.tag, t.tag));
        if (tree) sel.value = tree.tag;
        $('verGroup').hidden = trees.length < 2;
        const older = olderTree();
        const box = $('showChanges');
        box.disabled = !older;
        $('changesLabel').classList.toggle('disabled', !older);
        $('changesLabel').title = older
            ? 'Inks the nodes that are new or changed since the tree ' + older.tag + ': New = a name that tree does not have; Changed = the same name with different lines (where a node sits is not compared)'
            : 'The oldest tree kept has nothing older to compare with - pick a newer tree to see what changed';
        showChangeCount();
    }

    $('ver').addEventListener('change', () => {
        const t = trees.find(x => x.tag === $('ver').value);
        if (!t || (tree && tree.tag === t.tag)) return;
        saved.last = Object.assign({}, saved.last, { tree: t.tag, newest: trees[0].tag });
        verLoad = loadTree(t.tag, t.base).then(ok => { if (ok && model && state) keep(); return ok; });
    });

    $('showChanges').addEventListener('change', () => { showChanges = $('showChanges').checked; refreshChanges(); });

    /** The changes against the older tree (its data.json read once), while Show changes is ticked; the draw and the count follow. */
    function refreshChanges() {
        changeMap = null; changeFrom = null;
        const older = olderTree();
        const forTag = tree && tree.tag;
        changesReady = (async () => {
            if (showChanges && older && model) {
                try {
                    if (!olderData.has(older.tag)) olderData.set(older.tag, fetch(older.base + 'data.json').then(r => r.json()));
                    const json = await olderData.get(older.tag);
                    if (showChanges && tree && tree.tag === forTag) {
                        const t0 = performance.now();
                        changeMap = L.changes(model, json);
                        changeFrom = older.tag;
                        changeMs = performance.now() - t0;
                    }
                } catch (err) {
                    olderData.delete(older.tag);
                    post({ type: 'error', text: 'the tree ' + older.tag + ' could not be read for Show changes: ' + (err && err.message || err) });
                }
            }
            showChangeCount();
            hideTip();
            queueDraw();
            return changeMap;
        })();
        return changesReady;
    }

    /** "N new · M changed" beside the box, and the legend's two colours, while the changes are shown. */
    function showChangeCount() {
        let fresh = 0, moved = 0;
        if (changeMap) for (const c of changeMap.values()) { if (c.kind === 'new') fresh++; else moved++; }
        $('changeCount').textContent = changeMap ? fresh + ' new · ' + moved + ' changed' : '';
        $('changeCount').title = changeMap ? 'Against the tree ' + changeFrom + ', the whole tree (every class\'s ascendancy included)' : '';
        document.body.classList.toggle('changes', !!changeMap);
    }

    /** A sprite sheet (assets/<name>.json + .webp), or null when it cannot be read (drawn without it: dots and lines). */
    async function loadSheet(base, name) {
        try {
            const frames = await (await fetch(base + 'assets/' + name + '.json')).json();
            const img = new Image();
            img.src = base + 'assets/' + name + '.webp';
            await img.decode();
            const scale = parseFloat(frames.meta && frames.meta.scale);
            return { img, frames: frames.frames || {}, scale: scale > 0 ? scale : 1 };
        } catch (err) {
            return null;
        }
    }

    function sheetFrame(sheet, key) {
        const s = sheets[sheet];
        const f = s && s.frames[key];
        return f ? { img: s.img, f: f.frame, w: f.frame.w / s.scale, h: f.frame.h / s.scale } : null;
    }

    /** Per node, once per tree: its look (size key, frames, icons); the links with their arcs at GGG's positions; the main tree's bounds. */
    function prepare() {
        drawn = new Map();
        bounds = { minX: Infinity, minY: Infinity, maxX: -Infinity, maxY: -Infinity };
        for (const [id, m] of model.nodes) {
            const key = m.kind === 'mastery' ? 'mastery' : m.kind === 'classStart' ? 'classStart' : m.kind === 'ascStart' ? 'ascStart'
                : m.asc ? (m.kind === 'notable' || m.kind === 'keystone' ? 'ascNotable' : 'ascSmall') : m.kind;
            const oracle = m.raw.unlockConstraint && m.raw.unlockConstraint.ascendancy;
            const frameKey = oracle && (key === 'small' || key === 'notable') ? (key === 'small' ? 'oracleSmall' : 'oracleNotable') : key;
            drawn.set(id, { key, size: SIZE[key] || SIZE.small, frames: FRAMES[frameKey] || null });
            if (m.asc) continue; // the ascendancies are not part of the main tree's bounds (the build's own is drawn in the middle)
            bounds.minX = Math.min(bounds.minX, m.x); bounds.maxX = Math.max(bounds.maxX, m.x);
            bounds.minY = Math.min(bounds.minY, m.y); bounds.maxY = Math.max(bounds.maxY, m.y);
        }
        refreshIcons();
        // The links (PoB's BuildConnector): an edge with an orbit is an arc around (orbitX, orbitY); one between two nodes of one orbit of one group
        // circles the group's centre; any other is a straight line. Never to a class start, a mastery, a hidden-connection node, or between the
        // tree and an ascendancy (or two ascendancies).
        baseEdges = [];
        for (const e of edgeList(data)) {
            const a = model.nodes.get(String(e.from)), b = model.nodes.get(String(e.to));
            if (!a || !b) continue;
            if (a.kind === 'classStart' || b.kind === 'classStart' || a.kind === 'mastery' || b.kind === 'mastery') continue;
            if (a.hideConnection || b.hideConnection || a.asc !== b.asc) continue;
            const edge = { a: a.id, b: b.id, asc: a.asc, arc: null };
            let cx = null, cy = null;
            if (typeof e.orbitX === 'number' && typeof e.orbitY === 'number') { cx = e.orbitX; cy = e.orbitY; }
            else if (a.group === b.group && a.orbit === b.orbit && a.orbit > 0 && data.groups[a.group]) { cx = data.groups[a.group].x; cy = data.groups[a.group].y; }
            if (cx !== null) {
                const r = Math.hypot(a.x - cx, a.y - cy);
                const a0 = Math.atan2(a.y - cy, a.x - cx), a1 = Math.atan2(b.y - cy, b.x - cx);
                let sweep = a1 - a0;
                while (sweep > Math.PI) sweep -= 2 * Math.PI;
                while (sweep <= -Math.PI) sweep += 2 * Math.PI;
                if (r > 1) edge.arc = { cx, cy, r, a0, sweep };
            }
            baseEdges.push(edge);
        }
    }

    /**
     * The tree's links as { from, to, orbitX?, orbitY? }. GGG's 0.5 exports list them in data.edges; the 1.0 export (12-10) has no edges list -
     * each node's "out" names its links and its "connections" carry the arc's centre (orbitX, orbitY) for the ones drawn as arcs (VERIFIED on
     * 1.0.0: 6,612 out links, 2,227 connections, every connection's "to" in its node's "out"; 0.5.5's 6,076 edges = its 6,076 out links).
     */
    function edgeList(d) {
        if (Array.isArray(d.edges) && d.edges.length) return d.edges;
        const list = [];
        for (const [id, n] of Object.entries(d.nodes || {})) {
            const arcs = new Map();
            for (const c of n.connections || []) arcs.set(String(c.to), c);
            for (const o of n.out || []) {
                const c = arcs.get(String(o));
                list.push(c && typeof c.orbitX === 'number' && typeof c.orbitY === 'number'
                    ? { from: id, to: String(o), orbitX: c.orbitX, orbitY: c.orbitY } : { from: id, to: String(o) });
            }
        }
        return list;
    }

    /**
     * Where everything is drawn for this build: the main tree at GGG's positions; the build's ascendancy only, moved by one offset into the middle
     * of the tree (TreeLogic.placement); no other ascendancy at all. Rebuilt when the class or the ascendancy changes: the positions (at), the
     * hit-test buckets (grid), the links drawn (edges) and the ascendancy's art.
     * CLAUDE-CHOICE(tree-ascendancy-in-middle): replaces tree-ascendancy-discs - the build's ascendancy is drawn inside the ring of class starts on
     * its own art (background-<class>.webp, frame Class<its place in the class's list>), its circle's centre on the tree's centre (its start +
     * the class's offsetX / offsetY from data.json - GGG's placement, so its start sits beside its class's start); the other ascendancies are not
     * drawn; with "No ascendancy" none is | IMPLIES: the far-out ascendancy circles are gone (his picture 1); hover, allocate, search and the
     * summary work on the moved positions; an ascendancy whose nodes reach past 1,500 from its centre would show outside its art (0.5.2: at
     * most 1,424).
     */
    function layout() {
        shift = state ? L.placement(model, state) : null;
        at = new Map();
        grid = new Map();
        for (const [id, m] of model.nodes) {
            let x = m.x, y = m.y;
            if (m.asc) {
                if (!shift || m.asc !== shift.asc) continue;
                x += shift.dx; y += shift.dy;
            }
            at.set(id, { x, y });
            if (m.kind === 'mastery') continue;
            const cell = Math.floor(x / CELL) + ',' + Math.floor(y / CELL);
            if (!grid.has(cell)) grid.set(cell, []);
            grid.get(cell).push(id);
        }
        edges = [];
        for (const e of baseEdges) {
            if (e.asc && (!shift || e.asc !== shift.asc)) continue;
            const pa = at.get(e.a), pb = at.get(e.b);
            if (!pa || !pb) continue;
            const dx = e.asc ? shift.dx : 0, dy = e.asc ? shift.dy : 0;
            const edge = { a: e.a, b: e.b, asc: e.asc, arc: e.arc ? { ...e.arc, cx: e.arc.cx + dx, cy: e.arc.cy + dy } : null };
            const pad = edge.arc ? edge.arc.r : 0;
            edge.minX = Math.min(pa.x, pb.x) - pad; edge.maxX = Math.max(pa.x, pb.x) + pad;
            edge.minY = Math.min(pa.y, pb.y) - pad; edge.maxY = Math.max(pa.y, pb.y) + pad;
            edges.push(edge);
        }
        ascArt = null;
        if (shift) {
            const file = 'background-' + shift.cls.toLowerCase();
            const key = 'class' + shift.cls + ':Class' + shift.index;
            if (sheets[file]) ascArt = sheetFrame(file, key);
            else if (!artLoading.has(file)) {
                artLoading.add(file);
                const forTag = tree.tag;
                artReady = loadSheet(tree.base, file).then(loaded => {
                    if (!tree || tree.tag !== forTag) return; // T116: another tree was drawn meanwhile - its own art is read for it
                    sheets[file] = loaded;
                    if (!loaded) post({ type: 'error', text: 'the ascendancy art ' + file + ' was not read' });
                    if (shift && 'background-' + shift.cls.toLowerCase() === file) { ascArt = sheetFrame(file, 'class' + shift.cls + ':Class' + shift.index); queueDraw(); }
                });
            }
        }
    }

    /** A node's place as drawn now, or null when it is not on the tree (another ascendancy). */
    const pos = (id) => at.get(id) || null;

    /** The icon of each node as the build's class shows it (a class override may change it). */
    function refreshIcons() {
        if (!model) return;
        for (const id of model.nodes.keys()) refreshIcon(id);
    }

    /** One node's icon as the build shows it: its class's look, and the version picked on it (1.0). */
    function refreshIcon(id) {
        const m = model.nodes.get(id), d = drawn.get(id);
        if (!m || !d) return;
        const v = state ? L.viewIn(model, state, id) : L.view(model, id, null);
        d.iconOn = iconFrame(m, v.icon);
        const prefix = m.kind === 'keystone' ? 'keystone' : (m.kind === 'notable' ? 'notable' : 'normal');
        const look = (sheet, kind) => sheetFrame(sheet, kind + ':' + v.icon);
        d.iconOff = look('skills-disabled', prefix + 'Inactive') || look('skills-disabled', 'notableInactive') || look('skills-disabled', 'normalInactive')
            || look('skills-disabled', 'keystoneInactive') || d.iconOn;
        if (m.kind === 'mastery' && m.raw.activeEffectImage) {
            d.masteryOn = sheetFrame('mastery-effect-active', 'masteryEffectActive:' + m.raw.activeEffectImage);
            d.masteryOff = sheetFrame('mastery-effect-disabled', 'masteryEffectInactive:' + m.raw.activeEffectImage);
        }
    }

    /** A lit icon from the skills sheet, by the node's kind first. */
    function iconFrame(m, icon) {
        const prefix = m.kind === 'keystone' ? 'keystone' : (m.kind === 'notable' ? 'notable' : 'normal');
        const look = (kind) => sheetFrame('skills', kind + ':' + icon);
        return look(prefix + 'Active') || look('notableActive') || look('normalActive') || look('keystoneActive');
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // The build: class, ascendancy, allocation, saving
    // ---------------------------------------------------------------------------------------------------------------------------------------

    function fillPickers() {
        const cls = $('cls');
        cls.innerHTML = '';
        for (const c of classes) cls.add(new Option(c.name, c.name));
    }

    function fillAscendancies(c, ascId) {
        const asc = $('asc');
        asc.innerHTML = '';
        // CLAUDE-CHOICE(tree-no-ascendancy-option): the ascendancy picker starts with "No ascendancy" | IMPLIES: a build can be planned before the
        // trial; its points are kept under the class alone.
        asc.add(new Option('No ascendancy', ''));
        for (const a of c.ascendancies) asc.add(new Option(a.name, a.id));
        asc.value = ascId || '';
    }

    // T116: each game version keeps its own builds ("Witch|Witch1" for 0.5, "1.0 Witch|Witch1" for 1.0 - TreeLogic.buildKey).
    const keyOf = (c, ascId) => L.buildKey(tree && tree.tag, c.name, ascId);

    /** The build of this class and ascendancy, as kept (or a fresh one). */
    function pickBuild(clsName, ascId) {
        const c = classes.find(x => x.name === clsName) || classes[0];
        if (!c) return;
        if (ascId && !c.ascendancies.some(a => a.id === ascId)) ascId = null;
        $('cls').value = c.name;
        fillAscendancies(c, ascId);
        state = L.restore(model, c.index, ascId || null, saved.builds[keyOf(c, ascId)] || []);
        refreshIcons();
        layout();
        changed(false);
    }

    /** After any change to the build: the paths again, the counts, the search (a class override changes the lines), and kept. */
    function changed(save) {
        found = L.paths(model, state, 0);
        foundWs = [found, null, null, null];
        if (lit !== null && !setNodes(lit).length) lit = null; // the highlighted set's last node went
        hover = null; hoverPath = null; hoverRemove = null;
        hideTip();
        // 1.0's versions: a node's icon follows its pick (and goes back when it is removed); the pop-up closes with its node gone.
        for (const [id, m] of model.nodes) if (m.variants) refreshIcon(id);
        if (pickFor && !state.alloc.has(pickFor)) closePicker();
        applySearch();
        showPoints();
        renderTray();
        if (save) keep();
        queueDraw();
    }

    /** The paths for a weapon set's click (T108), worked out when first wanted after a change. */
    function foundFor(ws) {
        if (!foundWs[ws]) foundWs[ws] = L.paths(model, state, ws);
        return foundWs[ws];
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // Undo and redo (T105): Ctrl+Z, and Ctrl+Y or Ctrl+Shift+Z
    // ---------------------------------------------------------------------------------------------------------------------------------------

    /** The build as it is now, for the undo list: the tree's state and the .build it came from. */
    const snap = () => ({ tree: L.snapshot(state), build: buildFile });

    /** Before a change he makes: what the build was goes on the undo list. */
    function before() { if (model && state) L.record(hist, snap()); }

    /** A value from the undo or redo list put back: the pickers, the layout, the counts and the kept build follow. */
    function putBack(s) {
        if (!s) return false;
        state = L.fromSnapshot(s.tree);
        buildFile = s.build;
        const c = model.classes[state.classIndex];
        $('cls').value = c.name;
        fillAscendancies(classes.find(x => x.index === c.index) || c, state.ascId);
        refreshIcons();
        layout();
        changed(true);
        renderBuildNote();
        return true;
    }

    const undoStep = () => model && state && putBack(L.undo(hist, snap()));
    const redoStep = () => model && state && putBack(L.redo(hist, snap()));

    // CLAUDE-CHOICE(tree-undo-keys): Ctrl+Z undoes, Ctrl+Y and Ctrl+Shift+Z redo, wherever the page has the keys - but in a text box (the search,
    // the build's name, the points box) they stay the box's own | IMPLIES: undo in the search box undoes typing, not the tree; the keys reach the
    // page only while it has the focus (a click on the tree gives it).
    window.addEventListener('keydown', (e) => {
        if (!e.ctrlKey || e.altKey || e.metaKey) return;
        const t = e.target;
        if (t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA')) return;
        const k = e.key.toLowerCase();
        if (k === 'z' && !e.shiftKey) { e.preventDefault(); undoStep(); }
        else if (k === 'y' || (k === 'z' && e.shiftKey)) { e.preventDefault(); redoStep(); }
    });

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // The summary tray (T98): everything allocated added up (TreeLogic.summary), refreshed with every change while it is open; T108: the main
    // tree's totals, then each weapon set's; T106: the loaded .build's skills, read-only
    // ---------------------------------------------------------------------------------------------------------------------------------------

    let trayOpen = false;
    $('trayHandle').addEventListener('click', () => setTray(!trayOpen));

    function setTray(open) {
        trayOpen = open;
        $('stage').classList.toggle('trayOpen', open);
        $('tray').setAttribute('aria-hidden', open ? 'false' : 'true');
        if (open) renderTray(); else if (trayLit.size) { trayLit = new Map(); queueDraw(); }
    }

    const esc = (x) => String(x).replace(/[&<>"]/g, ch => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[ch]));

    // T120 (Dillon 12-11 02:41 UTC): "so it would say like Increased Damage 300% in smaller text it will say (120% Guaranteed, 180% conditional) then
    // hovering over would say which are guranteed and which are conditional and highlight the nodes on the tree contributing"; 02:46 UTC: "yes they
    // close like the chevron".
    // CLAUDE-CHOICE(tree-tray-kinds): the main tree's totals (with the ascendancy) are shown as headlines in sections - Grand totals, Damage, Speed,
    // Critical (TreeLogic.kinds) - each headline "Increased <what> N%" with "(X% guaranteed, Y% conditional)" under it, both parts always shown as
    // in his example; a headline is closed by default and its chevron opens its lines (Guaranteed, then Conditional); a section's chevron closes
    // the section; every line no headline takes is in "Other lines", open by default; hovering a headline shows its lines beside the tray and
    // rings its nodes, hovering any line rings that line's nodes; what is opened or closed is kept while the page is open | IMPLIES: the weapon
    // sets keep their plain lists (they are not sorted into headlines); a value below zero reads "-30%"; a line under a headline is also in no
    // other section, but a line feeding two headlines ("Attack Damage" feeds Attack Damage and Damage (all kinds)) is listed under both.
    const trayOpenHeads = new Set(), trayClosedSecs = new Set();
    let trayHeads = new Map(), trayLines = [], trayPlaces = [];
    // Dillon 12-13 (with a picture of his Duelist Bleed tree): "can I get tabs here for the different weapon sets because the numbers are wrong because its
    // filtering oout weapon set info" / "on the right".
    // CLAUDE-CHOICE(tree-tray-set-tabs): when a weapon set has nodes, the tray opens with two tabs, "Weapon set 1" and "Weapon set 2", each counting the
    // main tree (with the ascendancy) and that set's nodes together - every headline, the other lines and the unique effects - as the game has them while
    // that set is in hand; Weapon set 1 is shown first and the tab picked is kept while the page is open | IMPLIES: the two sets' plain lists at the foot
    // are gone (each set is in its tab's totals); with no set nodes the tray is as before; the count at the top is the shown tab's nodes.
    // 12-16: a third tab while the build has a third weapon set (or, after Manifold Master went, nodes on one).
    let trayTab = 1;
    const pct = (x) => (x < 0 ? '-' : '') + String(Math.abs(Math.round(x * 100) / 100)) + '%';
    const nodesText = (n) => '(' + n + (n === 1 ? ' node' : ' nodes') + ')';

    const trayBody = $('trayBody');
    trayBody.addEventListener('click', (e) => {
        const sec = e.target.closest('[data-sec]'), head = e.target.closest('[data-head]'), tab = e.target.closest('[data-tab]'), place = e.target.closest('[data-place]');
        if (place) { const p = trayPlaces[+place.dataset.place]; if (p) { fitTo(p.ids, 0.3); queueDraw(); } return; }
        if (tab) { trayTab = +tab.dataset.tab; if (lit !== null && lit > 0) { lit = setNodes(trayTab).length ? trayTab : null; showPoints(); queueDraw(); } }
        else if (sec) { const n = sec.dataset.sec; if (trayClosedSecs.has(n)) trayClosedSecs.delete(n); else trayClosedSecs.add(n); }
        else if (head) { const k = head.dataset.head; if (trayOpenHeads.has(k)) trayOpenHeads.delete(k); else trayOpenHeads.add(k); }
        else return;
        renderTray();
    });
    trayBody.addEventListener('mouseover', (e) => {
        const head = e.target.closest('[data-head]'), line = e.target.closest('[data-line]'), place = e.target.closest('[data-place]');
        if (place && trayPlaces[+place.dataset.place]) { lightTray(trayPlaces[+place.dataset.place].ids, []); hideTip(); }
        else if (head && trayHeads.has(head.dataset.head)) {
            const h = trayHeads.get(head.dataset.head);
            lightTray(h.guaranteedIds, h.conditionalIds);
            showHeadTip(h, head);
        } else if (line && trayLines[+line.dataset.line]) {
            const l = trayLines[+line.dataset.line];
            lightTray(l.conditional ? [] : l.ids || [], l.conditional ? l.ids || [] : []);
            hideTip();
        } else clearTray();
    });
    trayBody.addEventListener('mouseleave', clearTray);

    function lightTray(guaranteed, conditional) {
        trayLit = new Map();
        for (const id of conditional) trayLit.set(id, 'c');
        for (const id of guaranteed) trayLit.set(id, 'g'); // a node with a guaranteed and a conditional line is drawn solid
        queueDraw();
    }
    function clearTray() {
        if (trayLit.size) { trayLit = new Map(); queueDraw(); }
        hideTip();
    }

    /** A headline's lines in the hover box, to the left of the tray beside the headline. */
    function showHeadTip(h, el) {
        const part = (list, title) => {
            if (!list.length) return '';
            let s = '<div class="tipPart"><div class="beforeHead">' + title + ' - ' + list.length + (list.length === 1 ? ' line' : ' lines') + '</div>';
            for (const l of list.slice(0, 24)) s += '<div class="line">' + esc(l.text) + ' <span class="nodes">' + nodesText(l.nodes) + '</span></div>';
            if (list.length > 24) s += '<div class="line more">and ' + (list.length - 24) + ' more - open the headline for them all</div>';
            return s + '</div>';
        };
        tip.innerHTML = '<div class="name">Increased ' + esc(h.label) + ' ' + pct(h.value) + '</div>'
            + '<div class="kind">' + pct(h.guaranteed) + ' guaranteed, ' + pct(h.conditional) + ' conditional</div>'
            + part(h.lines.filter(l => !l.conditional), 'Guaranteed') + part(h.lines.filter(l => l.conditional), 'Conditional')
            + '<div class="cost lit">Ringed on the tree: solid guaranteed, dashed conditional</div>';
        tip.hidden = false;
        const st = $('stage').getBoundingClientRect(), tr = $('tray').getBoundingClientRect(), er = el.getBoundingClientRect(), r = tip.getBoundingClientRect();
        const cr = canvas.getBoundingClientRect();
        // The box goes where it hides the fewest ringed nodes (the first check showed it over the path it was lighting): beside the headline, the
        // top or the bottom left of the tray, then the same three at the tree's left edge; a tie keeps the earlier spot.
        // CLAUDE-CHOICE(tree-tray-tip-spot): six spots, a node counted as hidden within 16 px of the box.
        const lit = [...trayLit.keys()].map(pos).filter(Boolean).map(m => ({ x: m.x * view.scale + view.x + cr.left - st.left, y: m.y * view.scale + view.y + cr.top - st.top }));
        const right = Math.max(8, tr.left - st.left - r.width - 12), beside = Math.max(8, Math.min(er.top - st.top, st.height - r.height - 8)), bottom = Math.max(8, st.height - r.height - 8);
        const hides = ([x, y]) => lit.filter(p => p.x > x - 16 && p.x < x + r.width + 16 && p.y > y - 16 && p.y < y + r.height + 16).length;
        let best = [right, beside], fewest = hides(best);
        for (const s of [[right, 8], [right, bottom], [8, beside], [8, 8], [8, bottom]]) { const n = hides(s); if (n < fewest) { best = s; fewest = n; } }
        tip.style.left = best[0] + 'px';
        tip.style.top = best[1] + 'px';
    }

    /** The summary of the nodes on the weapon sets given (0 the main tree with the ascendancy; 0 and 1 the tree as it is with weapon set 1 in hand). */
    function summaryOf(...sets) {
        const alloc = new Set([...state.alloc].filter(id => sets.includes(L.modeOf(state, id))));
        return L.summary(model, { classIndex: state.classIndex, ascId: state.ascId, alloc, choice: state.choice });
    }

    // CLAUDE-CHOICE(tree-tray-weapon-sets): the tray shows the main tree's totals (with the ascendancy), then "Weapon set 1" and "Weapon set 2"
    // totals when a set has nodes, then the unique effects of all three (a set's marked "set 1" / "set 2"), then the .build's skills | IMPLIES: a
    // line on the main tree and on a set is two rows, never added together (the two sets are never active at once in the game).
    function renderTray() {
        if (!trayOpen || !model || !state) return;
        trayHeads = new Map(); trayLines = []; trayPlaces = [];
        const lineRow = (l) => { trayLines.push(l); return '<div class="row" data-line="' + (trayLines.length - 1) + '"><span class="text">' + esc(l.text) + '</span><span class="n">' + nodesText(l.nodes) + '</span></div>'; };
        const rows = (list) => list.map(lineRow).join('');
        const section = (name, count, inner) => {
            const closed = trayClosedSecs.has(name);
            return '<h3 class="sec' + (closed ? ' closed' : '') + '" data-sec="' + esc(name) + '"><span class="chev"></span>' + esc(name) + (count != null ? '<span class="from">' + count + '</span>' : '') + '</h3>' + (closed ? '' : inner);
        };
        const sets = [1, 2, 3].slice(0, L.setCount(model, state)).map(k => ({ k, s: summaryOf(k) })), tabs = sets.some(x => x.s.nodes > 0);
        if (trayTab > sets.length) trayTab = 1;
        const main = tabs ? summaryOf(0, trayTab) : summaryOf(0); // tree-tray-set-tabs: the main tree with the shown tab's set
        const total = main.nodes;
        $('trayCount').textContent = (total === 1 ? '1 node' : total + ' nodes') + (tabs ? ' with set ' + trayTab : '');
        let html = '';
        if (tabs) {
            const tabButton = (n, s) => '<button class="trayTab t' + n + (trayTab === n ? ' on' : '') + '" data-tab="' + n + '"><span class="sw"></span>Weapon set ' + n
                + '<span class="n">' + (s.nodes === 1 ? '1 node' : s.nodes + ' nodes') + '</span></button>';
            html += '<div class="trayTabs' + (sets.length > 2 ? ' three' : '') + '">' + sets.map(x => tabButton(x.k, x.s)).join('') + '</div>';
            html += placesOf(trayTab, section);
        }
        if (total === 0) html += '<div class="empty">Nothing taken yet: click nodes on the tree and their lines add up here.</div>';
        else {
            if (main.totals.length === 0) html += '<h3>Totals</h3><div class="empty">No numbered lines.</div>';
            else {
                const k = L.kinds(main);
                for (const s of k.sections) {
                    let inner = '';
                    for (const h of s.heads) {
                        trayHeads.set(h.key, h);
                        const open = trayOpenHeads.has(h.key);
                        inner += '<div class="head' + (open ? ' open' : '') + '" data-head="' + h.key + '"><div class="headTop"><span class="chev"></span><span class="label">Increased '
                            + esc(h.label) + '</span><span class="val">' + pct(h.value) + '</span></div><div class="split">(' + pct(h.guaranteed) + ' guaranteed, ' + pct(h.conditional) + ' conditional)</div></div>';
                        if (open) {
                            const g = h.lines.filter(l => !l.conditional), c = h.lines.filter(l => l.conditional);
                            inner += '<div class="headLines">' + (g.length ? '<div class="sub">Guaranteed</div>' + rows(g) : '') + (c.length ? '<div class="sub">Conditional</div>' + rows(c) : '') + '</div>';
                        }
                    }
                    html += section(s.name, null, inner);
                }
                html += section('Other lines', k.other.length, rows(k.other) || '<div class="empty">None.</div>');
            }
            const unique = main.unique.map(u => ({ ...u, set: '' }));
            html += '<h3>Unique effects</h3>';
            for (const u of unique) html += '<div class="row unique"><span class="text">' + esc(u.text) + '</span><span class="n">' + esc(u.from + u.set) + '</span></div>';
            if (unique.length === 0) html += '<div class="empty">None.</div>';
        }
        const skills = buildFile && Array.isArray(buildFile.skills) ? buildFile.skills : [];
        if (skills.length) {
            // CLAUDE-CHOICE(tree-build-skills): the .build's skills read-only - each skill's name and its supports' names, GGG's markup in
            // "additional_text" left out | IMPLIES: his notes on a support ("Rage 2 (T4)") are kept in the file but not shown here.
            html += '<h3>Skills <span class="from">from ' + esc(buildFile.file || 'the .build') + '</span></h3>';
            for (const k of skills) {
                const name = k && typeof k === 'object' ? k.id : k;
                // GGG's field is "support_skills"; "supports" is the older layout's
                const supports = (k && Array.isArray(k.support_skills) ? k.support_skills : k && Array.isArray(k.supports) ? k.supports : []).map(x => x && typeof x === 'object' ? x.id : x).filter(Boolean);
                html += '<div class="skill"><div class="text">' + esc(gemName(name)) + '</div>' + (supports.length ? '<div class="supports">' + esc(supports.map(gemName).join(' · ')) + '</div>' : '') + '</div>';
            }
        }
        $('trayBody').innerHTML = html;
    }

    /** A gem's shown name by its id in a .build ("Metadata/Items/Gem/SkillGemFireball"): the game data's name (the app's 'gems' message), else the id's last part. */
    let gemNames = {};
    function gemName(id) {
        const text = String(id || ''), last = text.slice(text.lastIndexOf('/') + 1);
        return gemNames[last.toLowerCase()] || L.cleanText(last);
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // A weapon set's points highlighted, and the list of where they are (Dillon 12-16 21:02 UTC: "have the ability to highlight weapon set points and
    // where they're being used")
    // CLAUDE-CHOICE(tree-highlight-sets): the weapon sets' counts at the top are buttons: a click lights that set's nodes in its colour, dims the rest of
    // the tree, brings them all into view and opens the Summary on that set, whose first section is "Where weapon set N's points are" - one row per
    // branch: its points, its notables, its small passives and the main-tree node it leaves from, and the set's Weapon Mastery; a row hovered rings its
    // nodes, a row clicked goes to them; "All sets" lights every set at once; the same button again turns it off | IMPLIES: the main tree stays faintly
    // gold while a set is lit, so it shows where a branch leaves it; nodes can be taken and removed while a set is lit.
    // ---------------------------------------------------------------------------------------------------------------------------------------

    /** The nodes of a weapon set (0: of every set), its Weapon Mastery included. */
    const setNodes = (ws) => model && state ? [...state.alloc].filter(id => { const k = L.modeOf(state, id); return ws === 0 ? k > 0 : k === ws; }) : [];

    function highlight(ws) {
        if (!model || !state) return;
        const ids = ws === null ? [] : setNodes(ws);
        if (ws !== null && (lit === ws || !ids.length)) {
            if (!ids.length) note(ws === 0 ? 'No node is on a weapon set yet.' : 'No node is on weapon set ' + ws + ' yet: ' + KEYS[ws] + ' a node to put it there.', true);
            ws = null;
        }
        lit = ws;
        if (lit !== null) {
            if (lit > 0) trayTab = lit;
            if (!trayOpen) setTray(true); else renderTray();
            fitTo(ids.filter(id => !model.nodes.get(id).asc), 0.3);
        }
        showPoints();
        queueDraw();
    }
    const KEYS = [null, 'middle-click or Ctrl+click', 'Alt+click', 'Shift+click'];

    /** The nodes brought into view, in the part of the page the open tray leaves free; never closer than `most`. */
    function fitTo(ids, most) {
        const spots = ids.map(pos).filter(Boolean);
        if (!spots.length) return;
        const xs = spots.map(p => p.x), ys = spots.map(p => p.y);
        const x0 = Math.min(...xs), x1 = Math.max(...xs), y0 = Math.min(...ys), y1 = Math.max(...ys);
        const free = trayOpen ? Math.max(200, W - $('tray').offsetWidth) : W;
        centreOn((x0 + x1) / 2, (y0 + y1) / 2, Math.min(most, free / (x1 - x0 + 900), H / (y1 - y0 + 900)));
        view.x -= (W - free) / 2;
    }

    /** The tray's "Where weapon set N's points are": a row per branch (L.setBranches), and the set's Weapon Mastery. */
    function placesOf(ws, section) {
        const list = L.setBranches(model, state, ws), mastery = L.masteryOf(model, state, ws);
        const pts = (n) => n + (n === 1 ? ' point' : ' points');
        let rows = '';
        const row = (ids, name, detail, n) => {
            trayPlaces.push({ ids });
            rows += '<div class="place" data-place="' + (trayPlaces.length - 1) + '" title="Click to go there"><div class="placeTop"><span class="text">' + name + '</span><span class="n">' + n + '</span></div>'
                + (detail ? '<div class="placeFrom">' + detail + '</div>' : '') + '</div>';
        };
        for (const b of list) {
            const big = b.notables.map(x => x.name), small = b.small.join(', ');
            row(b.ids, big.length ? '<b>' + esc(big.join(', ')) + '</b>' : esc(small), (big.length && small ? esc(small) + '<br>' : '') + (b.from ? (b.from.name === 'Attribute' ? '' : 'leaves the main tree at ' + esc(b.from.name)) : 'not linked to the main tree'), pts(b.points));
        }
        if (mastery) row([mastery], '<b>' + esc(L.viewIn(model, state, mastery).name) + '</b>', 'this set\'s Weapon Mastery', 'free');
        const total = list.reduce((t, b) => t + b.points, 0);
        return section('Where weapon set ' + ws + '\'s points are', pts(total) + (list.length > 1 ? ' in ' + list.length + ' places' : ''), rows || '<div class="empty">None yet: ' + KEYS[ws] + ' a node to put it on weapon set ' + ws + '.</div>');
    }

    $('wsPoints').addEventListener('click', (e) => { const b = e.target.closest('[data-set]'); if (b) highlight(+b.dataset.set); });

    function keep() {
        const c = model.classes[state.classIndex];
        const nodes = L.entries(model, state);
        saved.builds[keyOf(c, state.ascId)] = nodes;
        saved.last = Object.assign({}, saved.last, { cls: c.name, asc: state.ascId }); // T116: the tree picked ("tree", "newest") is kept too
        post({ type: 'save', key: keyOf(c, state.ascId), nodes, last: saved.last, weaponSetPoints: weaponSetPoints() });
    }

    // CLAUDE-CHOICE(tree-weapon-set-box): replaces tree-quest-points-box and tree-no-weapon-set-points - the box is "Weapon set points" (his name)
    // and holds each weapon set's points (N); the game's log fills it when it has the rewards (shown "from the game log"); a number he types stays
    // until the log's count changes; it is kept in skill-tree.json as "weaponSetPoints" | IMPLIES: the quest Passive Skill Points are no longer
    // typed: they come from the log only (0 while the log has none); round 18's saved "questPoints" is not read.
    function weaponSetPoints() {
        const v = parseInt($('wsp').value, 10);
        return Number.isFinite(v) && v > 0 ? Math.min(v, 99) : 0;
    }

    /** The log's counts (T109): the quest points into the main points; the weapon-set count into the box unless he typed one since it last changed. */
    function setLogPoints(m) {
        const ws = typeof m.weaponSet === 'number' ? m.weaponSet : null;
        const changedWs = ws !== logPoints.weaponSet;
        logPoints = { passive: typeof m.passive === 'number' ? m.passive : null, weaponSet: ws };
        if (ws !== null && (changedWs || !wsTyped)) { $('wsp').value = String(ws); wsTyped = false; }
        showPoints();
    }

    /**
     * "Level N", "Points: X spent of Y" (Y = level - 1 + the quest points from the log + points granted by allocated nodes, amber when X > Y),
     * "Weapon set 1: x of N", one button per weapon set (amber past N; a click highlights the set) and "Ascendancy X of 8".
     * CLAUDE-CHOICE(tree-level-unknown): with no level read, the points read "Points: X spent of -" and never turn amber | IMPLIES: until the
     * game's log has a level-up line, only the spent count shows.
     */
    function showPoints() {
        $('level').textContent = level ? 'Level ' + level : 'Level -';
        const fromLog = logPoints.weaponSet !== null && !wsTyped && weaponSetPoints() === logPoints.weaponSet;
        $('wspFrom').hidden = !fromLog;
        if (!model || !state) return;
        const n = L.counts(model, state);
        const quest = logPoints.passive || 0;
        const have = level ? (level - 1) + quest + n.granted : null;
        const N = weaponSetPoints(), b = L.budget(n, have, N); // tree-converted-points: Manifold Master's 6 for every set
        const points = $('points');
        points.textContent = 'Points: ' + n.main + ' spent of ' + (b.main === null ? '-' : b.main);
        points.classList.toggle('over', b.main !== null && n.main > b.main);
        points.title = 'Points you have = (level - 1) + ' + (logPoints.passive === null ? 'quest points (not in the game log yet: 0)' : quest + ' quest points from the game log')
            + ' + ' + n.granted + ' granted by allocated nodes' + (b.used ? ' - ' + b.used + ' the weapon sets use as Weapon Set points' : '') + '. Weapon-set nodes count apart (Weapon set points).';
        const used = [0, n.ws1, n.ws2, n.ws3], wsp = $('wsPoints');
        let pills = '';
        for (let k = 1; k <= n.sets; k++) {
            pills += '<button class="pill set ws' + k + (used[k] > b.perSet ? ' over' : '') + (lit === k ? ' on' : '') + '" data-set="' + k + '" title="' + (lit === k ? 'Stop highlighting weapon set ' + k
                : 'Highlight weapon set ' + k + '\'s nodes and list where its points are') + (n.toSets ? ' - of ' + N + ' Weapon Set points and ' + (b.perSet - N) + ' turned from Passive Skill Points' : '') + '"><span class="sw"></span>Weapon set ' + k + ': ' + used[k] + ' of ' + b.perSet + '</button>';
        }
        if (used.filter(x => x > 0).length > 1) pills += '<button class="pill set all' + (lit === 0 ? ' on' : '') + '" data-set="0" title="' + (lit === 0 ? 'Stop highlighting' : 'Highlight every weapon set at once, each in its colour') + '">All sets</button>';
        if (wsp.innerHTML !== pills) wsp.innerHTML = pills;
        document.body.classList.toggle('third', n.sets > 2);
        const ascPoints = $('ascPoints');
        // CLAUDE-CHOICE(tree-ascendancy-8): the ascendancy has 8 points (the game's four trials, two each); amber past 8 | IMPLIES: a 1.0 change
        // to the count needs this number changed.
        ascPoints.textContent = 'Ascendancy ' + n.asc + ' of 8';
        ascPoints.classList.toggle('over', n.asc > 8);
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // The class from the game's log (T107): "Can you also just fill in the ascendancy and class if you already know what both those are? If you
    // don't know, then don't bother."
    // ---------------------------------------------------------------------------------------------------------------------------------------

    /**
     * CLAUDE-CHOICE(tree-class-from-log): the log's bracket is matched to the tree's ascendancy names, then its class names ("Blood Mage" -> Witch +
     * Blood Mage; "Witch" -> Witch, its ascendancy as he had it when the class is already Witch, else none); picked when the tree is drawn, when the
     * sub-tab opens and when the bracket changes - never after a pick of his own (the pickers or a .build) until the bracket changes; a name the tree
     * does not show leaves the pickers alone | IMPLIES: ascending in the game (the bracket becomes the ascendancy) picks it here; switching to
     * another character picks its class; his own pick holds while he plays the same character.
     */
    function applyLogClass(initial) {
        if (!model || !logClass || handPicked) return;
        const who = L.classOf(model, logClass);
        const c = who && classes.find(x => x.index === who.classIndex);
        if (!c) return;
        let ascId = who.ascId;
        if (ascId && !c.ascendancies.some(a => a.id === ascId)) return;
        if (!ascId && state && state.classIndex === c.index) return;
        if (state && state.classIndex === c.index && state.ascId === ascId) return;
        if (!initial) before();
        pickBuild(c.name, ascId);
        keep();
        focusClassStart();
        note('Class from the game log: ' + c.name + (ascId ? ' - ' + c.ascendancies.find(a => a.id === ascId).name : ''));
    }

    $('cls').addEventListener('change', () => { before(); handPicked = true; pickBuild($('cls').value, null); keep(); focusClassStart(); });
    $('asc').addEventListener('change', () => { before(); handPicked = true; pickBuild($('cls').value, $('asc').value || null); keep(); });
    $('wsp').addEventListener('input', () => { wsTyped = true; showPoints(); if (model && state) keep(); });
    $('reset').addEventListener('click', () => {
        if (!model || !state) return;
        before();
        state = L.fresh(model, state.classIndex, state.ascId);
        changed(true);
    });
    $('fit').addEventListener('click', () => { fitWhole(); queueDraw(); });
    $('goStart').addEventListener('click', () => { focusClassStart(); queueDraw(); });
    $('goAsc').addEventListener('click', () => { focusAscendancy(); queueDraw(); });
    $('check').addEventListener('click', () => post({ type: 'checkNow' }));

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // .build files (T106): the game's BuildPlanner folder listed by the app; load one (the list or Browse), save the tree as one
    // ---------------------------------------------------------------------------------------------------------------------------------------

    let buildWait = null, saveWait = null; // check runs: the answer awaited

    function fillBuildList(files, folderFound) {
        const pick = $('builds');
        pick.innerHTML = '';
        pick.add(new Option(files.length ? 'Load a .build...' : (folderFound ? 'No .build files yet' : 'No BuildPlanner folder yet'), ''));
        for (const f of files) pick.add(new Option(f.name, f.file));
        pick.value = '';
    }

    $('builds').addEventListener('mousedown', () => post({ type: 'buildList' })); // the list read again as it opens
    $('builds').addEventListener('change', () => {
        const file = $('builds').value;
        if (file) post({ type: 'buildLoad', file });
        $('builds').value = '';
    });
    $('browse').addEventListener('click', () => post({ type: 'buildBrowse' }));
    $('saveBuild').addEventListener('click', () => saveBuild(false));
    $('overwrite').addEventListener('click', () => { $('confirm').hidden = true; saveBuild(true); });
    $('cancelSave').addEventListener('click', () => { $('confirm').hidden = true; note('Not saved.'); if (saveWait) { const w = saveWait; saveWait = null; w({ cancelled: true }); } });

    // CLAUDE-CHOICE(tree-build-note): what a load, a save or the log's class pick did shows over the top of the tree for 10 s (30 s when
    // something went wrong) | IMPLIES: a note is not kept anywhere; the app's log has the load's and the save's lines.
    let noteTimer = 0;
    function note(text, bad) {
        const el = $('buildNote');
        el.textContent = text || '';
        el.classList.toggle('bad', !!bad);
        el.hidden = !text;
        clearTimeout(noteTimer);
        if (text) noteTimer = setTimeout(() => { el.hidden = true; }, bad ? 30000 : 10000);
    }

    function renderBuildNote() {
        if (buildFile) $('buildName').value = buildFile.name || $('buildName').value;
    }

    /** A .build read by the app: its class and ascendancy picked, its nodes and weapon sets allocated (one undo step), its ids not in this tree told. */
    function loadBuild(file, obj) {
        if (!model) { note('The tree is not drawn yet.', true); return false; }
        const got = L.fromBuild(model, obj, state ? state.classIndex : null);
        if (got.error) { note(file + ': ' + got.error, true); return false; }
        const c = got.classIndex !== null ? classes.find(x => x.index === got.classIndex) : null;
        if (!c || (got.ascId && !c.ascendancies.some(a => a.id === got.ascId))) {
            note(file + ': ' + (got.ascendancy ? 'its ascendancy "' + got.ascendancy + '" is not in this tree' : 'it names no ascendancy and none of its passives is next to a class start') + ', so it was not loaded.', true);
            return false;
        }
        before();
        handPicked = true;
        state = L.restore(model, c.index, got.ascId, got.entries);
        buildFile = { file, obj, skills: got.skills, name: got.name };
        $('cls').value = c.name;
        fillAscendancies(c, got.ascId);
        refreshIcons();
        layout();
        changed(true);
        focusClassStart();
        renderBuildNote();
        const placed = L.entries(model, state);
        const on = [0, 1, 2, 3].map(k => placed.filter(e => typeof e === 'object' && e.weapon_set === k).length);
        const left = got.entries.length - placed.length;
        note('Loaded ' + file + ': ' + placed.length + ' nodes' + (on[1] + on[2] + on[3] ? ' (' + on[1] + ' on weapon set 1, ' + on[2] + ' on weapon set 2' + (on[3] ? ', ' + on[3] + ' on weapon set 3' : '') + ')' : '')
            + (got.missing.length ? '; not in this tree: ' + got.missing.join(', ') : '') + (left > 0 ? '; ' + left + ' not connected, left out' : ''), got.missing.length > 0 || left > 0);
        post({ type: 'buildLoaded', file, nodes: placed.length, weaponSet1: on[1], weaponSet2: on[2], weaponSet3: on[3], skills: got.skills.length, missing: got.missing, notConnected: left });
        return true;
    }

    function saveBuild(overwrite) {
        if (!model || !state) return;
        const name = $('buildName').value.trim();
        if (!name) { note('Type a name for the build first.', true); $('buildName').focus(); if (saveWait) { const w = saveWait; saveWait = null; w({ ok: false }); } return; }
        const made = L.toBuild(model, state, buildFile && buildFile.obj, name);
        pendingSave = made.file;
        // As text: a message object's fields would arrive in name order, and the file keeps its own order (TreeBuildFiles.ReadText).
        post({ type: 'buildSave', name, text: JSON.stringify(made.file), overwrite });
    }
    let pendingSave = null;

    function onBuildSaved(m) {
        if (m.exists) {
            $('confirmText').textContent = m.file + ' is already in the game\'s build folder.';
            $('confirm').hidden = false;
            note('');
            if (saveWait) { const w = saveWait; saveWait = null; w({ exists: true, file: m.file }); }
            return;
        }
        if (m.ok) {
            buildFile = { file: m.file, obj: pendingSave, skills: pendingSave && Array.isArray(pendingSave.skills) ? pendingSave.skills : [], name: m.name }; // T115: the Build object is the file
            note('Saved ' + m.file + ' to the game\'s build folder.');
        } else note('Not saved: ' + (m.error || 'the app could not write it'), true);
        pendingSave = null;
        if (saveWait) { const w = saveWait; saveWait = null; w({ ok: !!m.ok, file: m.file, error: m.error }); }
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // Search
    // ---------------------------------------------------------------------------------------------------------------------------------------

    let searchTimer = 0;
    $('search').addEventListener('input', () => { clearTimeout(searchTimer); searchTimer = setTimeout(() => { applySearch(); queueDraw(); }, 120); });

    function applySearch() {
        if (!model || !state) return;
        const q = $('search').value;
        matches = new Set(L.search(model, state, q));
        $('matches').textContent = L.words(q).length === 0 ? '' : (matches.size === 1 ? '1 match' : matches.size + ' matches');
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // The view: size, pan, zoom
    // ---------------------------------------------------------------------------------------------------------------------------------------

    function resize() {
        dpr = window.devicePixelRatio || 1;
        // The point in the middle stays in the middle when the page changes size (T97: full screen and back).
        if (W > 0 && H > 0) { view.x += (canvas.clientWidth - W) / 2; view.y += (canvas.clientHeight - H) / 2; }
        W = canvas.clientWidth; H = canvas.clientHeight;
        canvas.width = Math.max(1, Math.round(W * dpr));
        canvas.height = Math.max(1, Math.round(H * dpr));
        queueDraw();
    }
    new ResizeObserver(resize).observe(canvas);

    const minScale = () => Math.min(W / (bounds.maxX - bounds.minX + 1200), H / (bounds.maxY - bounds.minY + 1200)) * 0.8;
    // CLAUDE-CHOICE(tree-max-zoom): the closest zoom is 1.2 screen pixels per tree unit (a notable about 96 px) | IMPLIES: GGG's icons (drawn at
    // half their size in the sheets) are not shown larger than that.
    const MAX_SCALE = 1.2;

    function centreOn(x, y, scale) {
        view.scale = Math.max(minScale(), Math.min(MAX_SCALE, scale));
        view.x = W / 2 - x * view.scale;
        view.y = H / 2 - y * view.scale;
    }

    function fitWhole() {
        const s = Math.min(W / (bounds.maxX - bounds.minX + 600), H / (bounds.maxY - bounds.minY + 600));
        centreOn((bounds.minX + bounds.maxX) / 2, (bounds.minY + bounds.maxY) / 2, s);
    }

    /** CLAUDE-CHOICE(tree-open-at-class-start): the tree opens on the class start at a zoom showing the icons | IMPLIES: "Whole tree" fits all of it. */
    function focusClassStart() {
        if (!model || !state) return;
        const c = model.classes[state.classIndex];
        const m = c && model.nodes.get(c.startId);
        if (m) centreOn(m.x * 0.85, m.y * 0.85, 0.22);
    }

    function focusAscendancy() {
        if (!model || !state) return;
        // The ascendancy sits in the tree's middle (layout): its circle, 3,000 across, fills most of the view.
        if (shift) centreOn(0, 0, Math.min(W, H) / 3300);
        else focusClassStart();
    }

    /**
     * T108, the weapon set a click is for. Dillon 12-10 06:1x: "with middle mouse button, maybe like holding control, or it does like weapon set 1,
     * and then holding control like alt, it does weapon set 2".
     * CLAUDE-CHOICE(tree-weapon-set-mouse): his T108 as CLAUDE'S READING - weapon set 1 = a middle click, or Ctrl + left click; weapon set 2 =
     * Ctrl + Alt + a left or middle click, or Alt + a middle click; a plain left click is the main tree | IMPLIES: Alt + a left click alone is a
     * main-tree click; holding Ctrl, or Ctrl + Alt, shows the hover's path in that set's colour before the click.
     */
    // T114 (Dillon 12-10 16:06 UTC): "Can we change it to be Alt left click is for weapon set 2?" - Alt held now means weapon set 2 on any click
    // (Alt + left, Ctrl + Alt + left, Alt + middle); this replaces the IMPLIES above (Alt + a left click alone was a main-tree click).
    // CLAUDE-CHOICE(tree-third-set-key): Shift + click is weapon set 3 (Dillon 12-16 21:02 UTC: "It needs to be able to handle a third weapon set") - the key
    // his other two leave free | IMPLIES: Shift + a left click was a main-tree click; with no third set yet it takes nothing and the hover box says why.
    const wsOf = (e, middle) => e.altKey ? 2 : e.shiftKey ? 3 : (middle || e.ctrlKey ? 1 : 0);

    let drag = null, middle = null, lastPointer = null;
    canvas.addEventListener('mousedown', (e) => {
        if (pickFor && e.button !== 2) closePicker(); // a click on the tree closes the versions pop-up, nothing picked
        if (e.button === 1) { e.preventDefault(); middle = { x: e.clientX, y: e.clientY }; return; } // no auto-scroll: a middle click is a weapon set's
        if (e.button !== 0) return;
        drag = { x: e.clientX, y: e.clientY, vx: view.x, vy: view.y, moved: false };
    });
    canvas.addEventListener('auxclick', (e) => e.preventDefault());
    // 1.0: a right-click on a taken node with versions opens its pop-up (to pick, or pick another).
    canvas.addEventListener('contextmenu', (e) => {
        e.preventDefault();
        const id = nodeAt(e.offsetX, e.offsetY);
        if (id && state && state.alloc.has(id) && model.nodes.get(id).variants) openPicker(id);
    });
    window.addEventListener('mousemove', (e) => {
        if (drag && (e.buttons & 1)) {
            const dx = e.clientX - drag.x, dy = e.clientY - drag.y;
            if (!drag.moved && Math.hypot(dx, dy) > 4) { drag.moved = true; canvas.classList.add('dragging'); hideTip(); }
            if (drag.moved) { view.x = drag.vx + dx; view.y = drag.vy + dy; queueDraw(); return; }
        }
        if (e.target === canvas) { lastPointer = { x: e.offsetX, y: e.offsetY }; pointerAt(e.offsetX, e.offsetY, wsOf(e, false)); }
    });
    window.addEventListener('mouseup', (e) => {
        if (e.button === 1 && middle) {
            const at = middle;
            middle = null;
            if (e.target === canvas && Math.hypot(e.clientX - at.x, e.clientY - at.y) <= 4) clickAt(e.offsetX, e.offsetY, wsOf(e, true));
            return;
        }
        if (!drag) return;
        const wasDrag = drag.moved;
        drag = null;
        canvas.classList.remove('dragging');
        if (!wasDrag && e.target === canvas && e.button === 0) clickAt(e.offsetX, e.offsetY, wsOf(e, false));
    });
    // Ctrl, Alt or Shift pressed or let go over the tree: the hover's path again for the set those keys mean.
    const keysChanged = (e) => { if ((e.key === 'Control' || e.key === 'Alt' || e.key === 'Shift') && lastPointer && hover) pointerAt(lastPointer.x, lastPointer.y, wsOf(e, false)); };
    window.addEventListener('keydown', keysChanged);
    window.addEventListener('keyup', keysChanged);
    canvas.addEventListener('mouseleave', () => { if (!drag) { setHover(null); hideTip(); } });
    canvas.addEventListener('wheel', (e) => {
        e.preventDefault();
        if (!model) return;
        const factor = Math.pow(1.0015, -e.deltaY);
        const s = Math.max(minScale(), Math.min(MAX_SCALE, view.scale * factor));
        const tx = (e.offsetX - view.x) / view.scale, ty = (e.offsetY - view.y) / view.scale;
        view.scale = s;
        view.x = e.offsetX - tx * s;
        view.y = e.offsetY - ty * s;
        queueDraw();
        pointerAt(e.offsetX, e.offsetY);
    }, { passive: false });

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // Hover and click
    // ---------------------------------------------------------------------------------------------------------------------------------------

    /** The node under a screen point: the nearest within its frame (at least 9 px), from the buckets around it. */
    function nodeAt(sx, sy) {
        if (!model) return null;
        const tx = (sx - view.x) / view.scale, ty = (sy - view.y) / view.scale;
        const gx = Math.floor(tx / CELL), gy = Math.floor(ty / CELL);
        let best = null, bestD = Infinity;
        for (let i = -1; i <= 1; i++) for (let j = -1; j <= 1; j++) {
            for (const id of grid.get((gx + i) + ',' + (gy + j)) || []) {
                if (!L.visible(model, state, id)) continue;
                const p = at.get(id), d = drawn.get(id);
                const reach = Math.max((d.size.frame || 40) / 2, 9 / view.scale);
                const dist = Math.hypot(p.x - tx, p.y - ty);
                if (dist <= reach && dist < bestD) { best = id; bestD = dist; }
            }
        }
        return best;
    }

    function setHover(id, ws) {
        ws = ws || 0;
        if (id === hover && ws === hoverWs) return;
        hover = id;
        hoverWs = ws;
        hoverPath = null; hoverRemove = null;
        if (id && state) {
            if (state.alloc.has(id)) {
                const removes = L.wouldRemove(model, state, id);
                if (removes.length) hoverRemove = new Set(removes);
            } else if (!L.blockedReason(model, state, id, ws, foundFor(0))) {
                const p = L.pathTo(model, state, id, foundFor(ws));
                if (p && p.length) hoverPath = new Set(p);
            }
        }
        canvas.classList.toggle('pointing', !!id);
        queueDraw();
    }

    function pointerAt(sx, sy, ws) {
        const id = nodeAt(sx, sy);
        setHover(id, ws);
        if (id) showTip(id, sx, sy); else hideTip();
    }

    /**
     * A click on a node: an unallocated one is taken with its path for the main tree or weapon set `ws`; an allocated one is removed with what hangs
     * on it (one undo step each).
     * CLAUDE-CHOICE(tree-weapon-set-remove): any click on an allocated node removes it - the same weapon-set click again on a weapon-set node (his
     * T108 as CLAUDE'S READING), and also a plain or other-set click, as PoB's tree does - but a weapon-set click never removes a main-tree keystone
     * or jewel socket (PoB) | IMPLIES: there is no "move this node to the other set" click; remove it and take it again.
     */
    function clickAt(sx, sy, ws) {
        ws = ws || 0;
        const id = nodeAt(sx, sy);
        if (!id || !state) return;
        const m = model.nodes.get(id);
        const was = snap();
        let pick = null;
        if (state.alloc.has(id)) {
            if (ws > 0 && L.modeOf(state, id) === 0 && (m.kind === 'keystone' || m.kind === 'socket')) return;
            if (L.deallocate(model, state, id).length === 0) return;
        } else {
            const added = L.allocate(model, state, id, foundFor(ws), ws);
            if (added.length === 0) return;
            // CLAUDE-CHOICE(tree-choice-picker): taking a node with versions (1.0's Lessons in War, Formative Years, ...) opens its pop-up at once -
            // the node clicked first, else the first one the path took | IMPLIES: a path through two such nodes asks for one; the other is picked
            // with a right-click (its hover box says so).
            pick = m.variants ? id : (added.find(a => model.nodes.get(a).variants) || null);
        }
        L.record(hist, was);
        changed(true);
        pointerAt(sx, sy, ws);
        if (pick && !L.choiceOf(state, pick)) openPicker(pick);
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // 1.0's versions (Dillon 12-11 01:25 UTC, the Master at Arms: "this ascendancy has multiple selections after selecting one node but that
    // doesnt show up is that available in the data?"): a node with versions (isMultipleChoiceVariant) is picked in a pop-up - opened when the node
    // is taken, and by a right-click on it after.
    // ---------------------------------------------------------------------------------------------------------------------------------------

    const picker = $('picker');

    function openPicker(id) {
        const list = L.choices(model, id);
        if (!list) return;
        pickFor = id;
        hideTip();
        const esc = (s) => String(s).replace(/[&<>"]/g, ch => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[ch]));
        const m = model.nodes.get(id);
        const base = L.view(model, id, state.classIndex);
        const now = L.choiceOf(state, id);
        let html = '<div class="pickHead"><div><div class="pickName">' + esc(base.name) + '</div>';
        for (const line of base.stats) for (const part of line.split('\n')) html += '<div class="pickNote">' + esc(part) + '</div>';
        html += '</div><button class="pickClose" title="Close (Esc)">&#x2715;</button></div><div class="pickList">';
        for (const c of list) {
            html += '<button class="pickCard' + (c.key === now ? ' on' : '') + '" data-key="' + esc(c.key) + '"><canvas width="52" height="52"></canvas><div class="pickBody">'
                + '<div class="pickCardName">' + esc(c.name) + (c.key === now ? ' <span class="pickNow">Picked</span>' : '') + '</div>';
            for (const line of c.lines) for (const part of line.split('\n')) if (part.trim()) html += '<div class="line">' + esc(part) + '</div>';
            if (c.skill) {
                // the skill's name once: its line ("Grants Skill: Blades of the Blackguard") already names it
                if (!c.lines.some(l => l.includes(c.skill.name))) html += '<div class="pickSkill">' + esc(c.skill.name) + '</div>';
                if (c.skill.text) html += '<div class="pickSkillText">' + esc(c.skill.text) + '</div>';
            }
            html += '</div></button>';
        }
        html += '</div>';
        picker.innerHTML = html;
        picker.hidden = false;
        const cards = picker.querySelectorAll('.pickCard');
        list.forEach((c, i) => {
            const fr = iconFrame(m, c.icon);
            const cv = cards[i].querySelector('canvas');
            if (!fr || !cv) return;
            const g = cv.getContext('2d');
            g.drawImage(fr.img, fr.f.x, fr.f.y, fr.f.w, fr.f.h, 0, 0, cv.width, cv.height);
        });
        picker.querySelector('.pickClose').addEventListener('click', closePicker);
        cards.forEach(b => b.addEventListener('click', () => choose(b.dataset.key)));
    }

    function closePicker() { pickFor = null; picker.hidden = true; picker.innerHTML = ''; }

    /** A version picked: one undo step, the icon, the totals and the kept build follow. */
    function choose(key) {
        const id = pickFor;
        if (!id || !state || !state.alloc.has(id)) { closePicker(); return; }
        if (L.choiceOf(state, id) !== key) {
            before();
            L.setChoice(model, state, id, key);
            changed(true);
        }
        closePicker();
        queueDraw();
    }

    // Esc closes the pop-up only (it does not reach the page's own Esc, which hands it to the app).
    window.addEventListener('keydown', (e) => {
        if (e.key === 'Escape' && pickFor) { e.preventDefault(); e.stopImmediatePropagation(); closePicker(); }
    }, true);

    function hideTip() { tip.hidden = true; }

    function showTip(id, sx, sy) {
        const m = model.nodes.get(id);
        const v = L.viewIn(model, state, id);
        const esc = (s) => String(s).replace(/[&<>"]/g, ch => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[ch]));
        let kind = KIND_TEXT[m.kind] || 'Passive';
        let kindClass = m.kind === 'notable' ? 'notable' : m.kind === 'keystone' ? 'keystone' : '';
        if (m.asc) {
            const named = model.classes[state.classIndex].ascendancies.find(a => a.id === m.asc);
            kind = (named && named.name ? named.name : 'Ascendancy') + (m.kind === 'ascStart' ? ' - start' : m.kind === 'notable' ? ' - notable' : ' - passive');
            kindClass = 'asc';
        }
        // T116 (Dillon 12-10 16:06 UTC): "when you hover over them, I'd love like a little banner in the top right that it says either changed or new".
        // CLAUDE-CHOICE(tree-change-banner-with-box): the banner shows while Show changes is ticked (the changes are worked out then); a Changed node
        // also shows its lines in the older tree when that name had one set of lines there | IMPLIES: with the box off the hover box is as before.
        const ch = changeMap && changeMap.get(id);
        let html = (ch ? '<div class="badge ' + ch.kind + '">' + (ch.kind === 'new' ? 'New' : 'Changed') + '</div>' : '')
            + '<div class="name' + (ch ? ' badged' : '') + '">' + esc(v.name || kind) + '</div><div class="kind ' + kindClass + '">' + esc(kind) + '</div>';
        for (const line of v.stats) for (const part of line.split('\n')) html += '<div class="line">' + esc(part) + '</div>';
        // CLAUDE-CHOICE(tree-choice-tip): a picked node's box shows the version (its name and lines) and where it was picked; a node with versions
        // not yet picked lists them by name with their own lines | IMPLIES: the box grows by a few lines on these 15 ascendancy nodes.
        const list = m.variants ? L.choices(model, id) : null;
        if (list && v.overridden) {
            html += '<div class="cost pick">Picked on ' + esc(v.from) + ' - right-click to change</div>';
        } else if (list) {
            html += '<div class="versions"><div class="beforeHead">Versions</div>';
            for (const c of list) {
                html += '<div class="line verName">' + esc(c.name) + '</div>';
                for (const line of c.lines) for (const part of line.split('\n')) if (part.trim()) html += '<div class="line verLine">' + esc(part) + '</div>';
            }
            html += '</div>';
            if (state.alloc.has(id)) html += '<div class="cost pick">Right-click to pick a version</div>';
        }
        if (ch && ch.kind === 'changed' && ch.before) {
            html += '<div class="before"><div class="beforeHead">Before (tree ' + esc(changeFrom) + ')</div>';
            for (const line of ch.before) for (const part of line.split('\n')) html += '<div class="line">' + esc(part) + '</div>';
            if (ch.before.length === 0) html += '<div class="line">(no lines)</div>';
            html += '</div>';
        }
        if (m.kind === 'classStart' || m.kind === 'ascStart') { /* a start: no cost */ }
        else if (state.alloc.has(id)) {
            const more = hoverRemove ? hoverRemove.size - 1 : 0;
            const set = L.modeOf(state, id);
            if (set) html += '<div class="cost ws' + set + '">Weapon set ' + set + (m.setMastery ? '\'s Weapon Mastery' : '') + '</div>';
            html += '<div class="cost remove">Allocated - click to remove' + (more > 0 ? ' (and ' + more + ' more that hang on it)' : '') + '</div>';
        } else if (L.blockedReason(model, state, id, hoverWs, foundFor(0))) {
            html += '<div class="cost none">' + esc(L.blockedReason(model, state, id, hoverWs, foundFor(0))) + '</div>';
        } else if (hoverPath && m.setMastery) {
            const set = L.masterySet(model, state, m, hoverWs);
            html += '<div class="cost ws' + set + '">Free: weapon set ' + set + '\'s Weapon Mastery' + (L.masteryOf(model, state, set) ? ' (in place of the one it has)' : '') + (hoverPath.size > 1 ? ', +' + (hoverPath.size - 1) + (hoverPath.size === 2 ? ' point' : ' points') + ' to reach it' : '') + '</div>';
        } else if (hoverPath) {
            const set = hoverWs && !m.asc ? hoverWs : 0;
            html += '<div class="cost' + (set ? ' ws' + set : '') + '">+' + hoverPath.size + (hoverPath.size === 1 ? ' point' : ' points') + (set ? ' on weapon set ' + set : '') + '</div>';
        } else if (m.asc && m.asc !== state.ascId) {
            html += '<div class="cost none">Another ascendancy</div>';
        } else {
            html += '<div class="cost none">Not connected to your tree</div>';
        }
        tip.innerHTML = html;
        tip.hidden = false;
        const pad = 16, rect = tip.getBoundingClientRect();
        let x = sx + pad, y = sy + pad;
        if (x + rect.width > W - 8) x = sx - rect.width - pad;
        if (y + rect.height > H - 8) y = Math.max(8, H - rect.height - 8);
        tip.style.left = Math.max(8, x) + 'px';
        tip.style.top = Math.max(8, y) + 'px';
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // Drawing
    // ---------------------------------------------------------------------------------------------------------------------------------------

    function queueDraw() {
        if (frameQueued) return;
        frameQueued = true;
        requestAnimationFrame(() => { frameQueued = false; draw(); });
    }

    /** The node's state for its frame: 0 unallocated, 1 on the hover's path, 2 allocated. */
    function nodeState(id) {
        if (state.alloc.has(id)) return 2;
        if (hoverPath && hoverPath.has(id)) return 1;
        return 0;
    }

    /** Is the weapon set drawn at full strength: nothing highlighted, or it is (or all are)? */
    const shownSet = (k) => lit === null || lit === 0 || lit === k;
    let DIM = { rest: 1, main: 1 }; // how strong the rest of the tree, and the main tree's own nodes, are drawn (tree-highlight-sets)

    function draw() {
        const t0 = performance.now();
        DIM = lit === null ? { rest: 1, main: 1 } : { rest: 0.22, main: 0.5 };
        ctx.setTransform(1, 0, 0, 1, 0, 0);
        ctx.fillStyle = C.canvas;
        ctx.fillRect(0, 0, canvas.width, canvas.height);
        if (!model || !state) { lastDrawMs = performance.now() - t0; return; }
        const s = view.scale;
        // The visible part in tree units (a margin so nothing pops at the edge).
        const margin = 200;
        const vx0 = (-view.x) / s - margin, vy0 = (-view.y) / s - margin;
        const vx1 = (W - view.x) / s + margin, vy1 = (H - view.y) / s + margin;
        const inView = (x, y, r) => x + r >= vx0 && x - r <= vx1 && y + r >= vy0 && y - r <= vy1;
        ctx.setTransform(dpr * s, 0, 0, dpr * s, dpr * view.x, dpr * view.y);

        // The centre: GGG's main circle behind the class starts.
        const centre = sheetFrame('group-background', 'startNode:MainCircle');
        if (centre && inView(0, 0, 2000)) {
            const size = centre.w;
            ctx.globalAlpha = 0.55;
            ctx.drawImage(centre.img, centre.f.x, centre.f.y, centre.f.w, centre.f.h, -size / 2, -size / 2, size, size);
            ctx.globalAlpha = 1;
        }

        // The build's ascendancy, in the middle on its art (layout; with "No ascendancy" nothing is drawn here).
        if (shift && inView(0, 0, 1500)) {
            const size = ascArt ? ascArt.w : 3000; // its art is a circle 3,000 across (1,500 px at the sheet's 0.5); the ring shows while it loads
            if (ascArt) {
                ctx.save();
                ctx.globalAlpha = 0.85;
                ctx.beginPath();
                ctx.arc(0, 0, size / 2, 0, Math.PI * 2);
                ctx.clip();
                ctx.drawImage(ascArt.img, ascArt.f.x, ascArt.f.y, ascArt.f.w, ascArt.f.h, -size / 2, -size / 2, size, size);
                ctx.restore();
            }
            ctx.beginPath();
            ctx.arc(0, 0, size / 2, 0, Math.PI * 2);
            ctx.lineWidth = Math.max(8, 1.5 / s);
            ctx.strokeStyle = C.violet;
            ctx.stroke();
        }

        // The masteries' pictures (behind the links): lit when a node next to it is allocated.
        const zoomedIn = SIZE.small.frame * s >= 9;
        if (zoomedIn) {
            for (const [id, m] of model.nodes) {
                if (m.kind !== 'mastery') continue;
                const p = pos(id);
                if (!p || !inView(p.x, p.y, 200)) continue;
                const d = drawn.get(id);
                const near = m.links.some(o => state.alloc.has(o));
                const pic = near ? d.masteryOn : d.masteryOff;
                if (!pic) continue;
                const size = pic.w;
                ctx.globalAlpha = (near ? 0.9 : 0.45) * DIM.rest;
                ctx.drawImage(pic.img, pic.f.x, pic.f.y, pic.f.w, pic.f.h, p.x - size / 2, p.y - size / 2, size, size);
            }
            ctx.globalAlpha = 1;
        }

        // The links, in batches (PoB's connector states): normal, on the hover's path, allocated; red for what a removal would take.
        const batches = { normal: new Path2D(), path: new Path2D(), alloc: new Path2D(), remove: new Path2D(), ws1: new Path2D(), ws2: new Path2D(), ws3: new Path2D(), path1: new Path2D(), path2: new Path2D(), path3: new Path2D() };
        const pathBatch = hoverWs ? batches['path' + hoverWs] : batches.path; // T108: a set's path in its colour
        for (const e of edges) {
            if (e.maxX < vx0 || e.minX > vx1 || e.maxY < vy0 || e.minY > vy1) continue;
            if (!L.visible(model, state, e.a) || !L.visible(model, state, e.b)) continue;
            const aOn = state.alloc.has(e.a), bOn = state.alloc.has(e.b);
            let batch;
            if (hoverRemove && hoverRemove.has(e.a) && (hoverRemove.has(e.b) || bOn) || hoverRemove && hoverRemove.has(e.b) && aOn) batch = batches.remove;
            else if (aOn && bOn) { const k = L.modeOf(state, e.a) || L.modeOf(state, e.b); batch = k ? batches['ws' + k] : batches.alloc; }
            else if (hoverPath && (hoverPath.has(e.a) || aOn) && (hoverPath.has(e.b) || bOn)) batch = pathBatch;
            else batch = batches.normal;
            const a = pos(e.a), b = pos(e.b);
            batch.moveTo(a.x, a.y);
            if (e.arc) batch.arc(e.arc.cx, e.arc.cy, e.arc.r, e.arc.a0, e.arc.a0 + e.arc.sweep, e.arc.sweep < 0);
            else batch.lineTo(b.x, b.y);
        }
        const width = Math.max(10, 1.4 / s);
        ctx.lineCap = 'round';
        const stroke = (path, colour, w) => { ctx.lineWidth = w; ctx.strokeStyle = colour; ctx.stroke(path); };
        ctx.globalAlpha = DIM.rest;
        stroke(batches.normal, C.edge, width);
        ctx.globalAlpha = DIM.main;
        stroke(batches.alloc, C.gold, width * 1.6);
        for (const k of [1, 2, 3]) { ctx.globalAlpha = shownSet(k) ? 1 : DIM.rest; stroke(batches['ws' + k], C['ws' + k], width * (lit !== null && shownSet(k) ? 2.6 : 1.6)); }
        ctx.globalAlpha = 1;
        stroke(batches.path, C.teal, width * 1.6);
        for (const k of [1, 2, 3]) stroke(batches['path' + k], C['ws' + k], width * 1.6);
        stroke(batches.remove, C.red, width * 1.6);

        // The nodes: icons and frames when they are big enough to see, else dots.
        if (zoomedIn) drawNodes(inView); else drawDots(inView);

        // The class starts' names, and the ascendancy's, when far enough out to read them as places.
        drawLabels(inView);

        lastDrawMs = performance.now() - t0;
    }

    function drawNodes(inView) {
        const s = view.scale;
        for (const [id, m] of model.nodes) {
            if (m.kind === 'mastery') continue;
            const p = pos(id);
            if (!p || !inView(p.x, p.y, 80)) continue;
            if (!L.visible(model, state, id)) continue; // a Warband's stand-in goes once a Warband is picked (tree-warband-stand-ins)
            const d = drawn.get(id);
            const st = nodeState(id);
            if (m.kind === 'classStart') {
                ctx.beginPath();
                ctx.arc(p.x, p.y, 70, 0, Math.PI * 2);
                ctx.lineWidth = Math.max(10, 2 / s);
                ctx.strokeStyle = st === 2 ? C.gold : '#4A4D5A';
                ctx.stroke();
                continue;
            }
            const mode = st === 2 ? L.modeOf(state, id) : 0;
            const strong = id === hover || st === 1 || (mode > 0 && shownSet(mode));
            ctx.globalAlpha = strong ? 1 : st === 2 && mode === 0 ? DIM.main : DIM.rest;
            const icon = st === 2 ? d.iconOn : (st === 1 ? d.iconOn : d.iconOff);
            if (icon && d.size.icon > 0) {
                const is = icon.w;
                ctx.save();
                ctx.beginPath();
                ctx.arc(p.x, p.y, is / 2, 0, Math.PI * 2);
                ctx.clip();
                ctx.drawImage(icon.img, icon.f.x, icon.f.y, icon.f.w, icon.f.h, p.x - is / 2, p.y - is / 2, is, is);
                ctx.restore();
            }
            const frameName = d.frames && d.frames[st];
            const frame = frameName && sheetFrame('frame', 'frame:' + frameName);
            if (frame) {
                const fs = frame.w;
                ctx.drawImage(frame.img, frame.f.x, frame.f.y, frame.f.w, frame.f.h, p.x - fs / 2, p.y - fs / 2, fs, fs);
            } else if (d.size.frame > 0) {
                ctx.beginPath();
                ctx.arc(p.x, p.y, d.size.frame / 2, 0, Math.PI * 2);
                ctx.lineWidth = 4;
                ctx.strokeStyle = st === 2 ? C.gold : st === 1 ? C.teal : C.dot;
                ctx.stroke();
            }
            // T116: the inking of a new or changed node, under the other rings (a weapon set's, the search's, the hover's draw over it).
            const ch = changeMap && changeMap.get(id);
            if (ch) ring(p.x, p.y, d.size.frame / 2 + 14, ch.kind === 'new' ? C.fresh : C.changed, Math.max(8, 3 / s));
            const set = st === 2 ? mode : st !== 1 ? 0 : m.setMastery ? L.masterySet(model, state, m, hoverWs) : (hoverWs && !m.asc && m.kind !== 'keystone' && m.kind !== 'socket' ? hoverWs : 0);
            if (set) { // T108; a highlighted set's rings are wider
                const bold = lit !== null && shownSet(set) && st === 2;
                ring(p.x, p.y, d.size.frame / 2 + (bold ? 8 : 4), C['ws' + set], Math.max(bold ? 18 : st === 2 ? 10 : 6, (bold ? 4 : st === 2 ? 2.5 : 1.5) / s));
            }
            ctx.globalAlpha = 1;
            if (matches.has(id)) ring(p.x, p.y, d.size.frame / 2 + 12, C.teal, Math.max(6, 2.5 / s));
            const tray = trayLit.get(id); // T120: the nodes behind a hovered tray headline or line
            if (tray) {
                if (tray === 'c') ctx.setLineDash([Math.max(16, 7 / s), Math.max(10, 4 / s)]);
                ring(p.x, p.y, d.size.frame / 2 + 22, C.mod, Math.max(8, 3 / s));
                if (tray === 'c') ctx.setLineDash([]);
            }
            if (id === hover) ring(p.x, p.y, d.size.frame / 2 + 6, C.text, Math.max(4, 1.5 / s));
            if (hoverRemove && hoverRemove.has(id)) ring(p.x, p.y, d.size.frame / 2 + 6, C.red, Math.max(4, 2 / s));
        }
    }

    /** Far out: one dot per node, in a few batches by colour; the search's matches as rings that stay a readable size. */
    function drawDots(inView) {
        const s = view.scale;
        const groups = { normal: new Path2D(), path: new Path2D(), alloc: new Path2D(), big: new Path2D(), remove: new Path2D(), ws1: new Path2D(), ws2: new Path2D(), ws3: new Path2D() };
        const r0 = Math.max(1.6 / s, 18);
        for (const [id, m] of model.nodes) {
            if (m.kind === 'mastery') continue;
            const p = pos(id);
            if (!p || !inView(p.x, p.y, 60)) continue;
            if (!L.visible(model, state, id)) continue; // a Warband's stand-in goes once a Warband is picked (tree-warband-stand-ins)
            const st = nodeState(id);
            const big = m.kind === 'notable' || m.kind === 'keystone' || m.kind === 'socket';
            const k = st === 2 ? L.modeOf(state, id) : 0;
            const r = (big ? r0 * 1.5 : r0) * (lit !== null && k && shownSet(k) ? 1.7 : 1); // a highlighted set's dots are bigger
            const g = hoverRemove && hoverRemove.has(id) ? groups.remove : k ? groups['ws' + k] : st === 2 ? groups.alloc : st === 1 ? groups.path : big ? groups.big : groups.normal;
            g.moveTo(p.x + r, p.y);
            g.arc(p.x, p.y, r, 0, Math.PI * 2);
        }
        const fill = (path, c) => { ctx.fillStyle = c; ctx.fill(path); };
        ctx.globalAlpha = DIM.rest;
        fill(groups.normal, C.dot);
        fill(groups.big, '#8E8A7A');
        ctx.globalAlpha = DIM.main;
        fill(groups.alloc, C.gold);
        ctx.globalAlpha = 1;
        fill(groups.path, C.teal);
        for (const k of [1, 2, 3]) { ctx.globalAlpha = shownSet(k) ? 1 : DIM.rest; fill(groups['ws' + k], C['ws' + k]); }
        ctx.globalAlpha = 1;
        fill(groups.remove, C.red);
        if (changeMap && changeMap.size) {
            // T116: far out, the new and changed nodes as rings smaller than the search's (which draw over them).
            const rr = Math.max(4 / s, 45);
            const ringsNew = new Path2D(), ringsChanged = new Path2D();
            for (const [id, ch] of changeMap) {
                const m = model.nodes.get(id);
                const p = pos(id);
                if (!m || m.kind === 'mastery' || !p || !inView(p.x, p.y, rr)) continue;
                if (!L.visible(model, state, id)) continue; // a Warband's stand-in goes once a Warband is picked (tree-warband-stand-ins)
                const g = ch.kind === 'new' ? ringsNew : ringsChanged;
                g.moveTo(p.x + rr, p.y);
                g.arc(p.x, p.y, rr, 0, Math.PI * 2);
            }
            ctx.lineWidth = Math.max(2 / s, 10);
            ctx.strokeStyle = C.changed;
            ctx.stroke(ringsChanged);
            ctx.strokeStyle = C.fresh;
            ctx.stroke(ringsNew);
        }
        if (matches.size) {
            const rings = new Path2D();
            const rr = Math.max(6 / s, 60);
            for (const id of matches) {
                const p = pos(id);
                if (!p || !inView(p.x, p.y, rr)) continue;
                rings.moveTo(p.x + rr, p.y);
                rings.arc(p.x, p.y, rr, 0, Math.PI * 2);
            }
            ctx.lineWidth = Math.max(2 / s, 10);
            ctx.strokeStyle = C.teal;
            ctx.stroke(rings);
        }
        if (trayLit.size) {
            // T120: far out, the nodes behind a hovered tray headline or line as rings bigger than the search's (solid guaranteed, dashed conditional).
            const solid = new Path2D(), dashed = new Path2D();
            const rr = Math.max(8 / s, 80);
            for (const [id, k] of trayLit) {
                const p = pos(id);
                if (!p || !inView(p.x, p.y, rr)) continue;
                const g = k === 'c' ? dashed : solid;
                g.moveTo(p.x + rr, p.y);
                g.arc(p.x, p.y, rr, 0, Math.PI * 2);
            }
            ctx.lineWidth = Math.max(2.5 / s, 12);
            ctx.strokeStyle = C.mod;
            ctx.stroke(solid);
            ctx.setLineDash([Math.max(6 / s, 30), Math.max(4 / s, 20)]);
            ctx.stroke(dashed);
            ctx.setLineDash([]);
        }
    }

    function ring(x, y, r, colour, w) {
        ctx.beginPath();
        ctx.arc(x, y, r, 0, Math.PI * 2);
        ctx.lineWidth = w;
        ctx.strokeStyle = colour;
        ctx.stroke();
    }

    function drawLabels(inView) {
        const s = view.scale;
        ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
        ctx.textAlign = 'center';
        ctx.textBaseline = 'middle';
        // The ascendancy's name inside the top of its circle, once the circle is big enough to read it.
        if (shift && 1500 * s >= 60) {
            const a = model.classes[state.classIndex].ascendancies.find(x => x.id === shift.asc);
            ctx.font = '600 13px "Segoe UI", sans-serif';
            ctx.fillStyle = C.violet;
            ctx.fillText(a ? a.name : '', view.x, -1500 * s + view.y - 14);
        }
        ctx.font = '600 12px "Segoe UI", sans-serif';
        for (const c of classes) {
            const m = model.nodes.get(c.startId);
            if (!m || !inView(m.x, m.y, 100) || (s < 0.05 && !state.alloc.has(c.startId))) continue; // far out only the build's own class is named
            const names = classes.filter(x => x.startId === c.startId).map(x => x.name).join(' / ');
            if (classes.findIndex(x => x.startId === c.startId) !== classes.indexOf(c)) continue;
            ctx.fillStyle = state.alloc.has(c.startId) ? C.gold : C.muted;
            ctx.fillText(names, m.x * s + view.x, m.y * s + view.y + Math.max(16, 95 * s));
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // Claude's check runs only (the app sends testMode in 'init' only from a check run): the steps the app's check asks for, each answered once the
    // picture can be taken (two frames after the change).
    // ---------------------------------------------------------------------------------------------------------------------------------------

    function installCheck() {
        window.treeCheck = true;
    }

    // Two frames, or half a second when the browser paints no frames (a window it reads as hidden).
    const twoFrames = () => new Promise(r => { const t = setTimeout(r, 500); requestAnimationFrame(() => requestAnimationFrame(() => { clearTimeout(t); r(); })); });
    const screenOf = (id) => { const m = pos(id); return { x: m.x * view.scale + view.x, y: m.y * view.scale + view.y }; };

    const pointsNow = () => ({ points: $('points').textContent, pointsTitle: $('points').title, over: $('points').classList.contains('over'), ws: $('wsPoints').innerText.replace(/\s*\n\s*/g, ' · '),
        wsOver: !!$('wsPoints').querySelector('.over'), lit, box: $('wsp').value, fromLog: !$('wspFrom').hidden, level: $('level').textContent, asc: $('ascPoints').textContent });

    async function runCheck(m) {
        if (!testMode) return;
        let result = null;
        try {
            const a = m.args || {};
            switch (m.op) {
                case 'fit': fitWhole(); draw(); break;
                case 'class': pickBuild(a.cls, a.asc || null); focusClassStart(); draw(); break;
                case 'zoomStart': { const c = model.classes[state.classIndex]; const n = model.nodes.get(c.startId); centreOn(n.x * 0.85, n.y * 0.85, a.scale || 0.3); } draw(); break;
                case 'focusNode': { const n = pos(String(a.id)); centreOn(n.x, n.y, a.scale || 0.35); draw(); break; }
                case 'focusAsc': await artReady; focusAscendancy(); draw(); result = { art: !!ascArt, at: shift ? { startX: Math.round(shift.startX), startY: Math.round(shift.startY) } : null }; break;
                case 'focusBetween': {
                    const c = model.classes[state.classIndex], s0 = pos(c.startId), n = pos(String(a.id));
                    const span = Math.max(Math.abs(n.x - s0.x), Math.abs(n.y - s0.y)) + 900;
                    centreOn((n.x + s0.x) / 2, (n.y + s0.y) / 2, Math.min(W, H) / span);
                    draw();
                    break;
                }
                case 'middleOfPath': {
                    // The allocated chain from the class start to the node (a search over allocated nodes), and its middle node.
                    const c = model.classes[state.classIndex], prev = new Map([[c.startId, null]]), queue = [c.startId];
                    for (let h = 0; h < queue.length; h++) for (const o of model.nodes.get(queue[h]).links)
                        if (state.alloc.has(o) && !prev.has(o)) { prev.set(o, queue[h]); queue.push(o); }
                    const chain = [];
                    for (let at = String(a.id); at; at = prev.get(at)) chain.push(at);
                    result = chain.length > 2 ? { id: chain[Math.floor(chain.length / 2)], chain: chain.length } : null;
                    break;
                }
                case 'nearest': {
                    let best = null;
                    for (const [id, n] of model.nodes) {
                        if (n.kind !== (a.kind || 'keystone') || n.asc) continue;
                        const p = L.pathTo(model, state, id, found);
                        if (p && (!best || p.length < best.points)) best = { id, points: p.length, name: L.view(model, id, state.classIndex).name };
                    }
                    result = best;
                    break;
                }
                case 'farAscNotable': {
                    let best = null;
                    for (const [id, n] of model.nodes) {
                        if (n.asc !== state.ascId || n.kind !== 'notable') continue;
                        const p = L.pathTo(model, state, id, found);
                        if (p && (!best || p.length > best.points)) best = { id, points: p.length, name: L.view(model, id, state.classIndex).name };
                    }
                    result = best;
                    break;
                }
                case 'hover': { const p = screenOf(String(a.id)); canvas.dispatchEvent(new MouseEvent('mousemove', { clientX: p.x, clientY: p.y + canvas.getBoundingClientRect().top, bubbles: true })); pointerAt(p.x, p.y); result = { x: p.x, y: p.y, points: hoverPath ? hoverPath.size : 0, removes: hoverRemove ? hoverRemove.size : 0 }; break; }
                case 'click': { const p = screenOf(String(a.id)); clickAt(p.x, p.y, a.ws || 0); result = L.counts(model, state); break; }
                case 'unhover': setHover(null); hideTip(); break;
                case 'tray': {
                    // Through the handle's own click listener.
                    if (!!a.open !== trayOpen) $('trayHandle').click();
                    const sum = L.summary(model, state);
                    const kd = L.kinds(sum);
                    result = { open: trayOpen, nodes: sum.nodes, totals: sum.totals.length, unique: sum.unique.length, first: sum.totals.slice(0, 3).map(t => t.text + ' (' + t.nodes + ')'), uniques: sum.unique.slice(0, 3).map(u => u.text),
                               heads: kd.sections.flatMap(s => s.heads.map(h => s.name + ': ' + h.label + ' ' + h.value + ' (' + h.guaranteed + ' / ' + h.conditional + ', ' + h.lines.length + ' lines)')), other: kd.other.length };
                    break;
                }
                case 'trayHead': {
                    // T120, through the tray's own listeners: a headline opened (a click on it) and hovered; the first headline when the key is not there.
                    const key = trayHeads.has(a.key) ? a.key : [...trayHeads.keys()][0];
                    const el = () => key && $('trayBody').querySelector('[data-head="' + key + '"]');
                    if (a.open && el() && !el().classList.contains('open')) el().click();
                    if (a.hover && el()) el().dispatchEvent(new MouseEvent('mouseover', { bubbles: true }));
                    const h = trayHeads.get(key);
                    result = h ? { key, label: h.label, value: h.value, guaranteed: h.guaranteed, conditional: h.conditional, lines: h.lines.length, open: !!(el() && el().classList.contains('open')), lit: trayLit.size, tip: !tip.hidden, tipText: tip.innerText.slice(0, 400) } : { missing: a.key };
                    break;
                }
                case 'traySection': {
                    const el = $('trayBody').querySelector('[data-sec="' + a.name + '"]');
                    if (el) el.click();
                    result = { found: !!el, closed: trayClosedSecs.has(a.name) };
                    break;
                }
                case 'trayTab': {
                    // tree-tray-set-tabs, through the tab's own click: the tab picked, then what the tray shows.
                    const el = $('trayBody').querySelector('[data-tab="' + a.tab + '"]');
                    if (el) el.click();
                    const shown = summaryOf(0, trayTab), kd = L.kinds(shown);
                    result = { found: !!el, tab: trayTab, count: $('trayCount').textContent, nodes: shown.nodes, set1: summaryOf(1).nodes, set2: summaryOf(2).nodes, mainOnly: summaryOf(0).nodes,
                               heads: kd.sections.flatMap(s => s.heads.map(h => h.label + ' ' + h.value)), other: kd.other.length, unique: shown.unique.length };
                    break;
                }
                case 'trayLeave': trayBody.dispatchEvent(new MouseEvent('mouseleave')); result = { lit: trayLit.size, tip: !tip.hidden }; break;
                case 'takeConditional': {
                    // T120: the nearest main-tree node with a conditional line the tray counts under a headline, allocated as a click would - so the
                    // check sees a dashed ring and the conditional half of a headline.
                    let best = null;
                    for (const [id, n] of model.nodes) {
                        if (n.asc || state.alloc.has(id) || !at.has(id) || n.kind === 'keystone' || n.kind === 'classStart' || n.kind === 'ascStart') continue;
                        let hit = null;
                        for (const line of L.view(model, id, state.classIndex).stats.flatMap(s => s.split('\n'))) {
                            const h = L.headsOf(L.templateOf(line.trim()).template);
                            if (h && h.conditional && h.keys.length) { hit = { key: h.keys[0], line: line.trim() }; break; }
                        }
                        if (!hit) continue;
                        const p = L.pathTo(model, state, id, found);
                        if (p && p.length && (!best || p.length < best.points)) best = { id, points: p.length, ...hit };
                    }
                    if (best) { L.allocate(model, state, best.id, found); changed(true); draw(); }
                    result = best ? { ...best, name: L.view(model, best.id, state.classIndex).name } : null;
                    break;
                }
                case 'build': {
                    // A real build: the nearest keystone and the nearest notables, then the ascendancy's farthest notable - each allocated as a click would.
                    const take = (kind, asc) => {
                        let best = null;
                        for (const [id, n] of model.nodes) {
                            if (n.kind !== kind || (asc ? n.asc !== state.ascId : n.asc) || state.alloc.has(id) || !at.has(id)) continue;
                            const p = L.pathTo(model, state, id, found);
                            if (p && p.length && (!best || (asc ? p.length > best.n : p.length < best.n))) best = { id, n: p.length };
                        }
                        if (best) { L.allocate(model, state, best.id, found); changed(true); }
                        return best;
                    };
                    const got = [take('keystone')];
                    for (let i = 0; i < (a.notables || 4); i++) got.push(take('notable'));
                    if (state.ascId) { got.push(take('notable', true)); got.push(take('notable', true)); }
                    result = { taken: got.filter(Boolean).length, ...L.counts(model, state) };
                    draw();
                    break;
                }
                case 'wheel': {
                    // Through the page's own wheel listener: the point under the pointer stays put while the scale changes.
                    const r = canvas.getBoundingClientRect(), cx = r.left + W * 0.3, cy = r.top + H * 0.4;
                    const before = { scale: view.scale, tx: (W * 0.3 - view.x) / view.scale, ty: (H * 0.4 - view.y) / view.scale };
                    canvas.dispatchEvent(new WheelEvent('wheel', { deltaY: a.deltaY || -400, clientX: cx, clientY: cy, bubbles: true, cancelable: true }));
                    const after = { scale: view.scale, tx: (W * 0.3 - view.x) / view.scale, ty: (H * 0.4 - view.y) / view.scale };
                    result = { scaleBefore: +before.scale.toFixed(4), scaleAfter: +after.scale.toFixed(4), pointDrift: +Math.hypot(after.tx - before.tx, after.ty - before.ty).toFixed(3) };
                    break;
                }
                case 'drag': {
                    // Through the page's own mouse listeners: down on the canvas, moves and up on the window; a drag never allocates.
                    const r = canvas.getBoundingClientRect(), x0 = r.left + W / 2, y0 = r.top + H / 2;
                    const vx = view.x, vy = view.y, spent = L.counts(model, state).spent;
                    canvas.dispatchEvent(new MouseEvent('mousedown', { clientX: x0, clientY: y0, button: 0, buttons: 1, bubbles: true }));
                    for (let i = 1; i <= 10; i++) window.dispatchEvent(new MouseEvent('mousemove', { clientX: x0 + i * 20, clientY: y0 + i * 8, buttons: 1, bubbles: true }));
                    canvas.dispatchEvent(new MouseEvent('mouseup', { clientX: x0 + 200, clientY: y0 + 80, button: 0, bubbles: true }));
                    result = { movedX: Math.round(view.x - vx), movedY: Math.round(view.y - vy), spentUnchanged: L.counts(model, state).spent === spent };
                    break;
                }
                case 'search': $('search').value = a.text || ''; applySearch(); draw(); result = { matches: matches.size }; break;
                case 'level': level = a.level; showPoints(); break;
                case 'wsp': $('wsp').value = String(a.value); $('wsp').dispatchEvent(new Event('input')); result = pointsNow(); break;
                case 'counts': result = { ...L.counts(model, state), points: $('points').textContent, asc: $('ascPoints').textContent, level: $('level').textContent, over: $('points').classList.contains('over') }; break;
                // Round 20 (T105-T109): each through the page's own listeners where there is one.
                case 'points': result = pointsNow(); break;
                case 'reset': $('reset').click(); result = { ...L.counts(model, state), undo: hist.past.length }; break;
                case 'trayText': if (a.end) $('trayBody').scrollTop = 1e9; result = { text: a.end ? $('trayBody').innerText.slice(-1200) : $('trayBody').innerText.slice(0, 1500) }; break;
                case 'pickerState': result = { cls: $('cls').value, asc: $('asc').value, handPicked, logClass }; break;
                case 'character': onMessage({ type: 'character', cls: a.cls }); result = { cls: $('cls').value, asc: $('asc').value, handPicked }; break;
                case 'handPick': { const sel = $(a.asc !== undefined ? 'asc' : 'cls'); sel.value = a.asc !== undefined ? a.asc : a.cls; sel.dispatchEvent(new Event('change')); result = { cls: $('cls').value, asc: $('asc').value, handPicked }; break; }
                case 'mouse': {
                    // A weapon-set click as his mouse makes it: down and up on the node with the button and keys given.
                    const p = screenOf(String(a.id)), r = canvas.getBoundingClientRect();
                    const o = { clientX: r.left + p.x, clientY: r.top + p.y, button: a.button || 0, buttons: a.button === 1 ? 4 : 1, ctrlKey: !!a.ctrl, altKey: !!a.alt, shiftKey: !!a.shift, bubbles: true, cancelable: true };
                    canvas.dispatchEvent(new MouseEvent('mousedown', o));
                    canvas.dispatchEvent(new MouseEvent('mouseup', o));
                    result = { ...L.counts(model, state), mode: L.modeOf(state, String(a.id)), allocated: state.alloc.has(String(a.id)), points: $('points').textContent, ws: $('wsPoints').textContent };
                    break;
                }
                case 'key': {
                    window.dispatchEvent(new KeyboardEvent('keydown', { key: a.key, ctrlKey: !!a.ctrl, shiftKey: !!a.shift, bubbles: true, cancelable: true }));
                    result = { ...L.counts(model, state), cls: $('cls').value, asc: $('asc').value, nodes: state.alloc.size, undo: hist.past.length, redo: hist.future.length };
                    break;
                }
                case 'nearestFree': {
                    // The nearest unallocated node of a kind, for a weapon set (its path not through anything allocated).
                    let best = null;
                    const f = foundFor(a.ws || 0);
                    for (const [id, n] of model.nodes) {
                        if (n.kind !== (a.kind || 'notable') || n.asc || state.alloc.has(id) || (a.not || []).includes(id)) continue;
                        const p = L.pathTo(model, state, id, f);
                        if (p && p.length && (!best || p.length < best.points)) best = { id, points: p.length, name: L.view(model, id, state.classIndex).name };
                    }
                    result = best;
                    break;
                }
                // Round 59: a weapon set's button, a row of "where its points are" hovered or clicked, what the tray lists.
                case 'setButton': {
                    const b = $('wsPoints').querySelector('[data-set="' + a.set + '"]');
                    if (b) b.click();
                    draw();
                    result = { found: !!b, lit, trayOpen, scale: +view.scale.toFixed(3), shown: setNodes(lit === null ? -1 : lit).length, ws: $('wsPoints').innerText.replace(/\s*\n\s*/g, ' · '), note: $('buildNote').hidden ? '' : $('buildNote').textContent };
                    break;
                }
                case 'place': {
                    const rows = [...$('trayBody').querySelectorAll('[data-place]')], el = rows[a.row || 0];
                    if (el && a.hover) el.dispatchEvent(new MouseEvent('mouseover', { bubbles: true }));
                    if (el && a.click) { el.click(); draw(); }
                    result = { rows: rows.map(r => r.innerText.replace(/\s*\n\s*/g, ' | ')), ringed: trayLit.size, scale: +view.scale.toFixed(3) };
                    break;
                }
                case 'import': result = await window.TreeImportCheck(a); break;
                case 'branches': result = [1, 2, 3].map(k => ({ set: k, mastery: L.masteryOf(model, state, k), branches: L.setBranches(model, state, k).map(b => ({ points: b.points, notables: b.notables.map(x => x.name), from: b.from && b.from.name })) })); break;
                case 'byName': { for (const [id, n] of model.nodes) if (n.raw.name === a.name && (!a.asc || n.asc === a.asc)) { result = { id }; break; } break; }
                case 'buildLoad':
                    await new Promise(r => { buildWait = r; post({ type: 'buildLoad', file: a.file }); setTimeout(r, 8000); });
                    result = { ...L.counts(model, state), cls: $('cls').value, asc: $('asc').value, note: $('buildNote').textContent, name: $('buildName').value, skills: buildFile ? buildFile.skills.length : 0 };
                    break;
                case 'buildSave':
                    if (a.name !== undefined) $('buildName').value = a.name;
                    result = await new Promise(r => { saveWait = r; $('saveBuild').click(); setTimeout(() => r({ timeout: true }), 8000); });
                    result.note = $('buildNote').textContent; result.confirm = !$('confirm').hidden;
                    break;
                case 'confirm':
                    result = await new Promise(r => { saveWait = r; $(a.overwrite ? 'overwrite' : 'cancelSave').click(); setTimeout(() => r({ timeout: true }), 8000); });
                    result.note = $('buildNote').textContent; result.confirm = !$('confirm').hidden;
                    break;
                case 'buildList': result = { options: [...$('builds').options].map(o => o.textContent) }; break;
                case 'timePan': {
                    const frames = a.frames || 120, times = [];
                    const gaps = [];
                    let last = performance.now();
                    for (let i = 0; i < frames; i++) {
                        await new Promise(r => { const t = setTimeout(r, 100); requestAnimationFrame(() => { clearTimeout(t); r(); }); });
                        const now = performance.now(); gaps.push(now - last); last = now;
                        view.x += (i % 60 < 30 ? 6 : -6); view.y += (i % 40 < 20 ? 3 : -3);
                        draw();
                        times.push(lastDrawMs);
                    }
                    times.sort((x, y) => x - y); gaps.sort((x, y) => x - y);
                    const avg = times.reduce((t, x) => t + x, 0) / times.length;
                    result = { frames, scale: +view.scale.toFixed(3), drawAvgMs: +avg.toFixed(2), drawP95Ms: +times[Math.floor(times.length * 0.95)].toFixed(2),
                               drawMaxMs: +times[times.length - 1].toFixed(2), frameGapMedianMs: +gaps[Math.floor(gaps.length / 2)].toFixed(2) };
                    break;
                }
                // T116's checks: the version picker, Show changes and the hover's banner.
                case 'versions':
                    result = { trees: trees.map(t => t.tag), drawn: tree && tree.tag, options: [...$('ver').options].map(o => o.textContent), verHidden: $('verGroup').hidden,
                               changesDisabled: $('showChanges').disabled, last: saved.last || null, keys: Object.keys(saved.builds || {}),
                               alloc: state ? [...state.alloc].sort() : null };
                    break;
                case 'showChanges': {
                    const box = $('showChanges');
                    if (box.checked !== !!a.on) box.click();
                    await changesReady;
                    let fresh = 0, moved = 0;
                    if (changeMap) for (const c of changeMap.values()) { if (c.kind === 'new') fresh++; else moved++; }
                    result = { on: showChanges, checked: box.checked, new: fresh, changed: moved, from: changeFrom, ms: +changeMs.toFixed(1), count: $('changeCount').textContent,
                               legend: getComputedStyle(document.querySelector('#legend .chg')).display };
                    break;
                }
                case 'changedNode': {
                    // the node of that kind nearest the class's start (not an ascendancy's), one with its old lines first
                    const c = model.classes[state.classIndex], st = pos(c.startId);
                    let best = null, bestScore = Infinity;
                    for (const [id, ch] of changeMap || []) {
                        const n = model.nodes.get(id), p = pos(id);
                        if (ch.kind !== a.kind || !n || !p || n.asc || n.kind === 'mastery' || n.placeholder) continue;
                        const score = Math.hypot(p.x - st.x, p.y - st.y) + (a.kind === 'changed' && !(ch.before && ch.before.length) ? 1e7 : 0);
                        if (score < bestScore) { bestScore = score; best = { id, name: n.raw.name, kind: n.kind, before: ch.before || null, lines: L.view(model, id, state.classIndex).stats }; }
                    }
                    result = best || { none: true };
                    break;
                }
                case 'version': {
                    $('ver').value = a.tag;
                    $('ver').dispatchEvent(new Event('change'));
                    await verLoad;
                    await changesReady;
                    result = { drawn: tree && tree.tag, ...L.counts(model, state), cls: $('cls').value, asc: $('asc').value, showChanges, changesDisabled: $('showChanges').disabled,
                               changes: changeMap ? changeMap.size : 0, source: $('source').textContent, alloc: [...state.alloc].sort() };
                    break;
                }
                case 'tipText': {
                    const badge = tip.querySelector('.badge');
                    const r = badge && badge.getBoundingClientRect(), t = tip.getBoundingClientRect();
                    result = { text: tip.hidden ? '' : tip.innerText, badge: badge ? badge.textContent : null,
                               badgeTopRight: badge ? { right: Math.round(t.right - r.right), top: Math.round(r.top - t.top) } : null };
                    break;
                }
            }
            await twoFrames();
        } catch (err) {
            result = { error: String(err && err.message || err) };
        }
        post({ type: 'checkDone', id: m.id, result });
    }

    // Esc leaves the app's full screen (T97): the page has the keys while it has the focus, so it tells the app.
    window.addEventListener('keydown', (e) => { if (e.key === 'Escape') post({ type: 'escape' }); });

    // What the build importer (build-import.js) uses of the page.
    window.TreePage = {
        post, note, esc, gemName, highlight, testMode: () => testMode,
        trees: () => trees, drawnTag: () => tree && model ? tree.tag : null, model: () => model, classIndex: () => (state ? state.classIndex : null),
        classNames: () => classes.map(c => ({ index: c.index, name: c.name, ascendancies: c.ascendancies.map(x => ({ id: x.id, name: x.name })) })),
        /** Another tree drawn, as the version picker does it. */
        showTree: async (tag) => { if (tree && tree.tag === tag && model) return true; $('ver').value = tag; $('ver').dispatchEvent(new Event('change')); return verLoad; },
        show: (name, obj) => loadBuild(name, obj), unlit: () => { if (lit !== null) highlight(null); },
    };

    post({ type: 'ready' });
})();
