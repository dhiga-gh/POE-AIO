/*
 * The Skill tree page's pure logic (no drawing, no browser): the graph read from GGG's data.json, what is allocated, the shortest path to a node,
 * allocating it, removing a node and every node no longer connected to the class start, the points spent and the search. Runs in the page
 * (window.TreeLogic) and in node (the test, src/App/SkillTree/test/tree-logic.test.js).
 *
 * Parts of this file are ported from Path of Building Community (PoE2), MIT licence:
 *   Copyright (c) 2016 David Gowor
 *   Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the
 *   "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish,
 *   distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the
 *   following conditions: The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
 *   Software. THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
 *   MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY
 *   CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE
 *   SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
 * Ported (re-written in JavaScript, no calculations): the path rules of PassiveSpec.lua BuildPathFromNode (no path through a class or ascendancy
 * start, none between ascendancies or from the main tree into one, none away from a mastery, unlock constraints), what CountAllocNodes counts,
 * the multiple-choice options of AllocNode, the unlock check of PassiveTreeView.lua checkUnlockConstraints; the weapon sets (T108): AllocNode's
 * allocMode, CanPathThroughAllocMode, GetAllocationPath, GetEffectiveAllocationPath's promotion, CountAllocNodes' weaponSet1Used / weaponSet2Used
 * and PassiveTreeView.lua's shouldBlockGlobalNodeAllocation. PoB keeps a path per node rebuilt
 * after each change; this file does one breadth-first search from everything allocated, which gives the same shortest paths.
 */
(function (root, factory) {
    if (typeof module === 'object' && module.exports) module.exports = factory();
    else root.TreeLogic = factory();
})(typeof self !== 'undefined' ? self : this, function () {
    'use strict';

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // The model
    // ---------------------------------------------------------------------------------------------------------------------------------------

    /** The node's kind: what its frame and its tooltip say. */
    function kindOf(n) {
        if (n.classStartIndex) return 'classStart';
        if (n.isAscendancyStart) return 'ascStart';
        if (n.isMastery) return 'mastery';
        if (n.isJewelSocket) return 'socket';
        if (n.isKeystone) return 'keystone';
        if (n.isNotable) return 'notable';
        return 'small';
    }

    /** GGG's data.json read into the graph the page uses. Node ids are strings (data.json's keys). */
    function build(data) {
        const nodes = new Map();
        for (const id of Object.keys(data.nodes)) {
            if (id === 'root') continue;
            const n = data.nodes[id];
            if (typeof n.x !== 'number' || typeof n.y !== 'number') continue;
            nodes.set(id, {
                // sid: GGG's string id ("lightning14") - the name a .build file gives the node (T106)
                id, sid: typeof n.id === 'string' ? n.id : null, raw: n, x: n.x, y: n.y, kind: kindOf(n), asc: n.ascendancyId || null,
                group: n.group, orbit: n.orbit, links: [],
                unlock: n.unlockConstraint && Array.isArray(n.unlockConstraint.nodes) ? n.unlockConstraint.nodes.map(String) : null,
                choiceParent: n.isMultipleChoiceOption && n.multipleChoiceParent != null ? String(n.multipleChoiceParent) : null,
                hideConnection: !!n.hideConnection,
                // 1.0 (Dillon 12-11 01:25 UTC: "this ascendancy has multiple selections after selecting one node but that doesnt show up is that
                // available in the data?"): a node taken, then one of its versions picked (isMultipleChoiceVariant) - each version a skillOverrides
                // entry (its name, icon, lines) with the version's own lines and granted skill in variantEffects. Null on every other node.
                variants: n.isMultipleChoiceVariant && Array.isArray(n.variantEffects)
                    ? n.variantEffects.map(e => ({ key: String(e.effect), stats: Array.isArray(e.stats) ? e.stats : [], skill: e.grantedSkill || null }))
                        .filter(v => data.skillOverrides && data.skillOverrides[v.key])
                    : null,
                // GGG's data has a few entries with no name, icon or link (two of them by the Witch's start in 0.5.0): never drawn or searched.
                placeholder: !n.name && !(n.out || []).length && !(n.in || []).length,
            });
        }
        // Links both ways from in / out (an edge is one link whichever node lists it).
        const add = (a, b) => {
            if (a === b) return;
            const na = nodes.get(a), nb = nodes.get(b);
            if (!na || !nb) return;
            if (!na.links.includes(b)) na.links.push(b);
            if (!nb.links.includes(a)) nb.links.push(a);
        };
        for (const [id, m] of nodes) {
            for (const o of m.raw.out || []) add(id, String(o));
            for (const i of m.raw.in || []) add(id, String(i));
        }
        // Classes: each class's start (classStartIndex lists the classes sharing it) and its ascendancies' starts.
        const ascStart = new Map();
        for (const [id, m] of nodes) if (m.kind === 'ascStart' && m.asc) ascStart.set(m.asc, id);
        const classes = (data.classes || []).map((c, index) => {
            let startId = null;
            for (const [id, m] of nodes) if (m.kind === 'classStart' && m.raw.classStartIndex.includes(index)) { startId = id; break; }
            // index: the ascendancy's place in the class's list (1-based) - its art is the class's background frame "Class<index>" (Class0 is the
            // class's own; VERIFIED in 0.5.2: classRanger:Class1 Deadeye, Class2 the unnamed Ranger2 (the base art again), Class3 Pathfinder).
            // offsetX / offsetY: from the start to the centre of its circle (data.json's own placement; every node within about 1,430 of it).
            const ascendancies = (c.ascendancies || []).map((a, i) => ({
                id: a.id, name: a.name, index: i + 1, startId: ascStart.get(a.id) || null,
                count: [...nodes.values()].filter(m => m.asc === a.id).length,
                withLines: [...nodes.values()].filter(m => m.asc === a.id && (m.raw.stats || []).length > 0).length,
                offsetX: +a.offsetX || 0, offsetY: +a.offsetY || 0,
            }));
            return { index, name: c.name, startId, ascendancies, overrides: overridesOf(c.overridePairs) };
        });
        const bySid = new Map(), byChoiceSid = new Map();
        for (const [id, m] of nodes) if (m.sid) bySid.set(m.sid, id);
        // A version's own string id ("AscendancyDuelist1StyleSelection2Choice1") -> its node and version, for a .build that names the version.
        for (const [id, m] of nodes) for (const v of m.variants || []) {
            const o = data.skillOverrides[v.key];
            if (o && typeof o.id === 'string') byChoiceSid.set(o.id, { node: id, key: v.key });
        }
        // 1.0's Warbands (Dillon 12-11, the Master at Arms' "Warband: Training": "also i clicked this and the nodes coming off it are still the please
        // select vs their actual effects"): a node whose unlock constraint names a version's key, not a node (Lessons in War's Redblade 19007,
        // Mutewind 19993, Brinerot 20051), opens when that version is picked on its node. Each sits on the spot of one of that node's stand-ins
        // ("Warband: Training" - "Select a Warband to reveal new Passive Skills"), which shows until the pick and is never taken. VERIFIED on 1.0.0:
        // 12 such nodes, 4 per Warband, each within 1 unit of one of the 4 stand-ins linked to Lessons in War; no other node's constraint names a version.
        const versionOwner = new Map();
        for (const [id, m] of nodes) for (const v of m.variants || []) versionOwner.set(v.key, id);
        const standIns = new Map(); // the node with versions -> its stand-ins' ids
        for (const [id, m] of nodes) {
            for (const key of m.unlock || []) {
                const owner = versionOwner.get(key);
                if (!owner || nodes.has(key)) continue;
                const b = nodes.get(owner).links.map(x => nodes.get(x))
                    .find(x => x && x.id !== id && !x.raw.unlockConstraint && x.asc === m.asc && Math.hypot(x.x - m.x, x.y - m.y) < 10);
                if (!b) continue;
                if (!b.standIn) {
                    b.standIn = { owner, by: new Map() };
                    b.unlock = []; // drawn through unlocked / visible like any node with a constraint
                    if (!standIns.has(owner)) standIns.set(owner, []);
                    standIns.get(owner).push(b.id);
                }
                b.standIn.by.set(key, id);
            }
        }
        // Dillon 12-16 21:02 UTC: "our current setup doesn't allow us to handle a third weapon set. It needs to be able to handle a third weapon set."
        // VERIFIED on 1.0.0: one node gives it - Manifold Master (50042, the Duelist's Master at Arms: "Gain an additional Weapon Set / Select 1 free
        // Weapon Mastery for each Weapon Set", "6 Passive Skill Points become Weapon Set Skill Points"); the seven free "Weapon Mastery: ..." notables
        // are linked to it. Read from the lines, so a node GGG words the same way in a later tree counts by itself.
        const thirdSet = [];
        for (const [id, m] of nodes) {
            const text = (m.raw.stats || []).map(cleanText).join('\n');
            if (/^Gain an additional Weapon Set$/im.test(text)) thirdSet.push(id);
            if (/free Weapon Mastery for each Weapon Set/i.test(text)) for (const o of m.links) {
                const n = nodes.get(o);
                if (n.raw.isFree && n.asc === m.asc) n.setMastery = id;
            }
        }
        return { nodes, classes, overrides: data.skillOverrides || {}, bySid, byChoiceSid, versionOwner, standIns, thirdSet };
    }

    function overridesOf(pairs) {
        const map = new Map();
        if (pairs && !Array.isArray(pairs)) for (const k of Object.keys(pairs)) map.set(String(k), String(pairs[k]));
        return map;
    }

    /**
     * The classes the pickers offer: those with an ascendancy that shows.
     * CLAUDE-CHOICE(tree-playable-classes): an ascendancy shows only when it has a name, a start node and nodes with stat lines - decided from the
     * loaded tree's data each time, no fixed list (his T102: "For the ascendancies that don't have names, can we just remove them?" / "on like
     * launch day if that changes"); a class shows when one of its ascendancies does | IMPLIES: in 0.5.2 Ranger2 and Druid3 (17 nodes each, no
     * name, no lines) and Witch3b "Abyssal Lich" (no nodes) are gone, as are Marauder, Duelist, Shadow and Templar; one GGG names and fills on
     * launch day appears by itself. Only the build's own ascendancy is ever drawn (tree-ascendancy-in-middle, tree.js).
     */
    function showsAscendancy(a) { return !!(a.name && a.startId && a.withLines > 0); }

    function playableClasses(model) {
        return model.classes
            .map(c => ({ ...c, ascendancies: c.ascendancies.filter(showsAscendancy) }))
            .filter(c => c.startId && c.ascendancies.length > 0);
    }

    /**
     * Where the build's ascendancy is drawn: moved by one offset so the centre of its circle (its start + the class's offsetX / offsetY, GGG's own
     * placement) sits at the tree's centre, inside the ring of class starts - its start then sits beside its class's start (0.5.2: at 1,332 from
     * the centre, on the class start's line). Null with no ascendancy. { asc, dx, dy, startX, startY } in tree units.
     */
    function placement(model, state) {
        const cls = model.classes[state.classIndex];
        const a = cls && state.ascId ? cls.ascendancies.find(x => x.id === state.ascId) : null;
        const start = a && a.startId ? model.nodes.get(a.startId) : null;
        if (!start) return null;
        const dx = -(start.x + a.offsetX), dy = -(start.y + a.offsetY);
        return { asc: a.id, index: a.index, cls: cls.name, dx, dy, startX: start.x + dx, startY: start.y + dy };
    }

    /**
     * A node as the class shows it: the class's override (data.json classes[].overridePairs -> skillOverrides) or its own; with `pick` (a version's
     * key) on a node with versions, that version: its name, icon and lines, then the version's own lines it does not already have (VERIFIED on 1.0.0:
     * Shadow2's four "Target: Cadigan's Forge" versions share the name and the node's lines, and differ only by "Grants Skill: ..." in their own).
     */
    function view(model, id, classIndex, pick) {
        const m = model.nodes.get(id);
        if (!m) return null;
        const ver = pick != null && m.variants ? m.variants.find(x => x.key === String(pick)) : null;
        if (ver) {
            const o = model.overrides[ver.key];
            const stats = (o.stats || []).slice();
            for (const s of ver.stats) if (!stats.includes(s)) stats.push(s);
            return { name: o.name || m.raw.name || '', icon: o.icon || m.raw.icon || '', stats: stats.map(cleanText), overridden: true, chosen: ver.key, from: m.raw.name || '' };
        }
        const cls = classIndex != null ? model.classes[classIndex] : null;
        const over = cls && cls.overrides.get(id);
        const o = over && model.overrides[over];
        const src = o || m.raw;
        return { name: src.name || '', icon: src.icon || m.raw.icon || '', stats: (src.stats || []).map(cleanText), overridden: !!o };
    }

    /** The version picked on a node (its key), or null - only while the node is allocated (the game shows the node itself until it is taken). */
    function choiceOf(state, id) {
        return state && state.choice && state.alloc.has(id) ? state.choice.get(id) || null : null;
    }

    /** A node as the build shows it: its class's look, and the version picked on it. */
    function viewIn(model, state, id) { return view(model, id, state.classIndex, choiceOf(state, id)); }

    /**
     * The versions a node offers, for the picker: { key, name, icon, lines (the version's own), skill: { name, text } or null }; null when it has
     * none. A name two versions share (the four "Target: Cadigan's Forge") is shown as the skill it grants.
     */
    function choices(model, id) {
        const m = model.nodes.get(id);
        if (!m || !m.variants || m.variants.length === 0) return null;
        const names = m.variants.map(v => model.overrides[v.key].name || '');
        const shared = new Set(names.filter((n, i) => names.indexOf(n) !== i));
        return m.variants.map((v, i) => {
            const o = model.overrides[v.key];
            const skill = v.skill && (v.skill.typeLine || v.skill.baseType)
                ? { name: String(v.skill.typeLine || v.skill.baseType), text: cleanText(v.skill.secDescrText || '') } : null;
            return { key: v.key, name: shared.has(names[i]) && skill ? skill.name : names[i], icon: o.icon || m.raw.icon || '', lines: v.stats.map(cleanText), skill };
        });
    }

    /** Picks a version on a node (`key` one of its versions); false when the node has no such version. */
    function setChoice(model, state, id, key) {
        const m = model.nodes.get(id);
        if (!m || !m.variants || !m.variants.some(v => v.key === String(key))) return false;
        if (!state.choice) state.choice = new Map();
        const was = choiceOf(state, id);
        state.choice.set(id, String(key));
        // CLAUDE-CHOICE(tree-warband-swap): another Warband picked moves each of the old one's taken nodes to the new one's node on the same spot |
        // IMPLIES: the points spent stay where they were (the game would refund them); a node the new Warband has none on that spot for is dropped.
        if (was && was !== String(key)) moveToVersion(model, state, id, was, String(key));
        return true;
    }

    /** "[Minion|Minions] deal 10%" -> "Minions deal 10%"; "<underline>{Skill}" -> "Skill". */
    function cleanText(s) {
        return String(s)
            .replace(/\[([^\]|]+)\|([^\]]+)\]/g, '$2')
            .replace(/\[([^\]]+)\]/g, '$1')
            .replace(/<[^>]*>/g, '')
            .replace(/[{}]/g, '');
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // State: the class, the ascendancy and the allocated nodes
    // ---------------------------------------------------------------------------------------------------------------------------------------

    /** A fresh build: the class start allocated, and the ascendancy start when an ascendancy is picked (PoB's SelectClass / SelectAscendClass). */
    function fresh(model, classIndex, ascId) {
        const cls = model.classes[classIndex];
        const alloc = new Set();
        if (cls && cls.startId) alloc.add(cls.startId);
        const asc = cls && ascId ? cls.ascendancies.find(a => a.id === ascId) : null;
        if (asc && asc.startId) alloc.add(asc.startId);
        return { classIndex, ascId: asc ? asc.id : null, alloc, mode: new Map(), choice: new Map() };
    }

    /** Is it a weapon set's number (1, 2 or - with Manifold Master - 3)? */
    const isSet = (ws) => ws === 1 || ws === 2 || ws === 3;

    /** How many weapon sets the build has: 3 while the node that gives the third (model.thirdSet) is taken, else 2. */
    function setCount(model, state) { return (model.thirdSet || []).some(id => state.alloc.has(id)) ? 3 : 2; }

    /** The free Weapon Mastery taken for a weapon set (its node's id), or null. */
    function masteryOf(model, state, ws) {
        for (const id of state.alloc) { const m = model.nodes.get(id); if (m && m.setMastery && modeOf(state, id) === ws) return id; }
        return null;
    }

    /**
     * The weapon set a click gives a Weapon Mastery to: the click's own, else the first set without one; 0 when every set has one ("Select 1 free
     * Weapon Mastery for each Weapon Set"). The node that gives them gives the third set too, so it counts as taken (the path takes it).
     */
    function masterySet(model, state, m, ws) {
        const most = (model.thirdSet || []).includes(m.setMastery) ? 3 : setCount(model, state);
        if (isSet(ws)) return ws <= most ? ws : 0;
        for (let k = 1; k <= most; k++) if (masteryOf(model, state, k) === null) return k;
        return 0;
    }

    /** The Weapon Masteries of a build read from a file: one per weapon set - one with no set (PoB keeps none) gets the first set without one. */
    function settleMasteries(model, state) {
        const list = [...state.alloc].filter(id => model.nodes.get(id) && model.nodes.get(id).setMastery);
        const used = new Set();
        for (const id of list) { const k = modeOf(state, id); if (isSet(k) && k <= setCount(model, state) && !used.has(k)) used.add(k); else state.mode.delete(id); }
        for (const id of list) {
            if (modeOf(state, id)) continue;
            let k = 1;
            while (used.has(k)) k++;
            if (k > setCount(model, state)) { state.alloc.delete(id); continue; }
            used.add(k);
            state.mode.set(id, k);
        }
    }

    /** The weapon set a node is allocated to (PoB's allocMode): 0 the main tree, 1, 2 or 3. */
    function modeOf(state, id) { return (state.mode && state.mode.get(id)) || 0; }

    /** The state's weapon-set map, made when a state built by hand (the tests) has none. */
    function modes(state) { if (!state.mode) state.mode = new Map(); return state.mode; }

    /**
     * May the node be a weapon-set node? PoB's AllocNode gives allocMode 0 to an ascendancy node, a keystone and a jewel socket ("global" nodes);
     * a start or a mastery is never allocated by a click. The free Weapon Masteries (1.0) are the one ascendancy exception: each is a weapon set's.
     */
    function canBeWeaponSet(m) {
        if (m && m.setMastery) return true;
        return !!m && !m.asc && m.kind !== 'keystone' && m.kind !== 'socket' && m.kind !== 'classStart' && m.kind !== 'ascStart' && m.kind !== 'mastery';
    }

    /** One kept entry: "123", or { id: "123", weapon_set: 1 } - the .build file's own shape (T106) - or { id: "635", choice: "19007" } (1.0's versions). */
    function entryOf(e) {
        if (e && typeof e === 'object') return { id: String(e.id), mode: +(e.weapon_set || 0), choice: e.choice != null ? String(e.choice) : null };
        return { id: String(e), mode: 0, choice: null };
    }

    /** A saved build restored: its nodes (and weapon sets) on a fresh build, keeping only what is still connected (a newer tree may have moved things). */
    function restore(model, classIndex, ascId, ids) {
        const state = fresh(model, classIndex, ascId);
        for (const e of ids || []) {
            const { id, mode, choice } = entryOf(e);
            const m = model.nodes.get(id);
            if (!m) continue;
            state.alloc.add(id);
            if (isSet(mode) && canBeWeaponSet(m)) state.mode.set(id, mode);
            if (choice) setChoice(model, state, id, choice);
        }
        // a stand-in kept by a build made before 12-11 (when one could be taken): the picked Warband's node on its spot instead (tree-warband-stand-ins)
        for (const owner of (model.standIns && model.standIns.keys()) || []) moveToVersion(model, state, owner, null, choiceOf(state, owner));
        settleMasteries(model, state);
        prune(model, state);
        return state;
    }

    /**
     * The build as kept: the allocated nodes but the starts, each "id" or { id, weapon_set } (config\skill-tree.json); a node with a version picked
     * is { id, choice } (the version's key).
     */
    function entries(model, state) {
        const list = [];
        for (const id of state.alloc) {
            const m = model.nodes.get(id);
            if (!m || m.kind === 'classStart' || m.kind === 'ascStart') continue;
            const ws = modeOf(state, id), pick = choiceOf(state, id);
            if (!ws && !pick) { list.push(id); continue; }
            const e = { id };
            if (ws) e.weapon_set = ws;
            if (pick) e.choice = pick;
            list.push(e);
        }
        return list;
    }

    /**
     * PoB's checkUnlockConstraints: every node the constraint names is allocated - and, for 1.0's Warband nodes, every version it names is the one
     * picked on its node (build). A stand-in ("Warband: Training") is never taken.
     * CLAUDE-CHOICE(tree-warband-stand-ins): a stand-in shows until a Warband is picked and cannot be taken (its hover box says to pick one first),
     * as the game's own line says ("Select a Warband to reveal new Passive Skills") | IMPLIES: a kept build that took a stand-in gets the picked
     * Warband's node on its spot instead (restore), or loses it when no Warband is picked.
     */
    function unlocked(model, state, m) {
        if (m.standIn) return false;
        if (!m.unlock) return true;
        for (const id of m.unlock) {
            if (model.nodes.has(id)) { if (!state.alloc.has(id)) return false; continue; }
            const owner = model.versionOwner && model.versionOwner.get(id);
            if (!owner || choiceOf(state, owner) !== id) return false;
        }
        return true;
    }

    /**
     * Shown on the tree: a node with an unlock constraint only once it is met (the Oracle's Unseen Path nodes, a Warband's nodes); a stand-in until
     * a version that opens a node on its spot is picked.
     */
    function visible(model, state, id) {
        const m = model.nodes.get(id);
        if (!m || m.placeholder) return false;
        if (m.standIn) return !m.standIn.by.has(choiceOf(state, m.standIn.owner));
        return unlocked(model, state, m);
    }

    /** The stand-ins' spots of a node with versions: the node taken on each one's spot under `key` moved to `to`'s node there (setChoice, restore). */
    function moveToVersion(model, state, owner, key, to) {
        for (const b of (model.standIns && model.standIns.get(owner)) || []) {
            const by = model.nodes.get(b).standIn.by;
            const from = key === null ? b : by.get(key);
            if (!from || !state.alloc.has(from)) continue;
            state.alloc.delete(from);
            if (state.mode) state.mode.delete(from);
            const target = by.get(to);
            if (target) state.alloc.add(target);
        }
    }

    /**
     * May a path step from `from` to `to` (PoB's BuildPathFromNode rules)? Never into a class or ascendancy start, never away from a mastery or into
     * one, only within one ascendancy - except that a step from an allocated ascendancy node may go into the main tree ("Path of the X" nodes) -
     * never into another ascendancy than the build's, and only into a node whose unlock constraint is met.
     */
    function canStep(model, state, from, to, fromAllocated) {
        if (to.kind === 'classStart' || to.kind === 'ascStart') return false;
        if (from.kind === 'mastery' || to.kind === 'mastery') return false;
        if (to.asc && to.asc !== state.ascId) return false;
        if (from.asc !== to.asc && !(fromAllocated && from.asc && !to.asc)) return false;
        return unlocked(model, state, to);
    }

    /**
     * The shortest paths from what is allocated: one breadth-first search with every allocated node a start at 0, each unallocated node one point.
     * `ws` (T108): the weapon set allocated for - 0 the main tree, 1, 2 or 3. Ported from PoB's CanPathThroughAllocMode / GetAllocationPath ("Keep
     * the normal tree, weapon set 1, and weapon set 2 as separate pathing graphs"): weapon set w's paths start from the main tree's nodes and w's own,
     * never from the other set's or through them; the main tree's start from its own nodes and - as PoB's hover path does - from either set's, a
     * main allocation through a set's node making that branch main again (allocate). The main tree's nodes are put first, so of two equal ways the
     * one from the main tree is taken.
     * CLAUDE-CHOICE(tree-weapon-set-no-global): a weapon set's path never goes through a keystone or a jewel socket (PoB allocates them as main-tree
     * nodes - "Cannot allocate keystones while weapon set 1 is selected") | IMPLIES: a weapon-set click on a keystone or socket, or past one, takes
     * nothing; PoB would make a socket on the way a main node.
     * Returns { dist: Map id -> points, prev: Map id -> the node before it, ws }.
     */
    function paths(model, state, ws) {
        ws = isSet(ws) ? ws : 0;
        const dist = new Map(), prev = new Map();
        const queue = [];
        for (const id of state.alloc) if (modeOf(state, id) === 0) { dist.set(id, 0); queue.push(id); }
        for (const id of state.alloc) {
            const k = modeOf(state, id);
            if (k !== 0 && (ws === 0 || k === ws)) { dist.set(id, 0); queue.push(id); }
        }
        for (let head = 0; head < queue.length; head++) {
            const id = queue[head];
            const m = model.nodes.get(id);
            if (!m) continue;
            const here = dist.get(id);
            const fromAllocated = state.alloc.has(id);
            if (m.unlock && !unlocked(model, state, m)) continue;
            for (const other of m.links) {
                // An allocated node that is not a start of this search belongs to the other weapon set: never walked through.
                if (dist.has(other) || state.alloc.has(other)) continue;
                const o = model.nodes.get(other);
                if (!canStep(model, state, m, o, fromAllocated)) continue;
                if (ws > 0 && (o.kind === 'keystone' || o.kind === 'socket')) continue;
                dist.set(other, here + 1);
                prev.set(other, id);
                queue.push(other);
            }
        }
        return { dist, prev, ws };
    }

    /** The nodes a click on `target` allocates, the target first; null when it cannot be reached; [] when it is allocated. */
    function pathTo(model, state, target, found) {
        if (state.alloc.has(target)) return [];
        const p = found || paths(model, state);
        if (!p.dist.has(target)) return null;
        const list = [];
        for (let id = target; id != null && !state.alloc.has(id); id = p.prev.get(id)) list.push(id);
        return list;
    }

    /**
     * Why a weapon-set or main click on `target` takes nothing, or null (PoB's PassiveTreeView shouldBlockGlobalNodeAllocation and its tooltip's
     * warnings): a keystone or a jewel socket is never taken for a weapon set, nor for the main tree while it is connected to weapon-set nodes (the
     * way to it starts at one, or one is next to it).
     */
    function blockedReason(model, state, target, ws, found) {
        const m = model.nodes.get(target);
        if (m && m.standIn && !state.alloc.has(target)) {
            const owner = model.nodes.get(m.standIn.owner), name = owner ? owner.raw.name || 'its node' : 'its node';
            return state.alloc.has(m.standIn.owner) ? 'Pick a version on ' + name + ' first: right-click it' : 'Take ' + name + ' and pick a version first';
        }
        if (m && !state.alloc.has(target)) {
            if (m.setMastery && !masterySet(model, state, m, ws)) return 'Every weapon set has its Weapon Mastery: click with a set\'s key to change that set\'s';
            if (ws === 3 && !m.asc && setCount(model, state) < 3) {
                const giver = model.nodes.get((model.thirdSet || [])[0]);
                if (!giver) return 'This tree has no third weapon set';
                const who = model.classes.flatMap(c => c.ascendancies).find(a => a.id === giver.asc);
                return 'A third weapon set needs ' + giver.raw.name + (who && who.name ? ' (' + who.name + ')' : '');
            }
        }
        if (!m || state.alloc.has(target) || (m.kind !== 'keystone' && m.kind !== 'socket')) return null;
        const what = m.kind === 'keystone' ? 'A keystone' : 'A jewel socket';
        if (ws > 0) return what + ' is never a weapon-set node';
        const p = found && (found.ws || 0) === 0 ? found : paths(model, state, 0);
        const path = pathTo(model, state, target, p);
        const root = path && path.length ? p.prev.get(path[path.length - 1]) : null;
        if (root != null && modeOf(state, root) > 0 || m.links.some(o => state.alloc.has(o) && modeOf(state, o) > 0))
            return what + ' next to weapon-set nodes: remove them first';
        return null;
    }

    /**
     * The weapon-set branch from the main tree out to `root` (PoB's GetAllocationPath(pathRoot, pathRootMode, allocatedOnly)): the allocated nodes of
     * root's set on the shortest way from a main-tree node to it, root first.
     */
    function branchToMain(model, state, root) {
        const k = modeOf(state, root);
        const prev = new Map(), queue = [];
        for (const id of state.alloc) if (modeOf(state, id) === 0) { prev.set(id, null); queue.push(id); }
        for (let head = 0; head < queue.length && !prev.has(root); head++) {
            const m = model.nodes.get(queue[head]);
            if (!m) continue;
            for (const o of m.links) {
                if (prev.has(o) || !state.alloc.has(o) || modeOf(state, o) !== k) continue;
                if (!canStep(model, state, m, model.nodes.get(o), true)) continue;
                prev.set(o, queue[head]);
                queue.push(o);
            }
        }
        const chain = [];
        for (let id = root; id != null && modeOf(state, id) === k; id = prev.get(id)) chain.push(id);
        return chain;
    }

    /**
     * Allocates the path to `target` (AllocNode) for weapon set `ws` (0 the main tree - T108): every node on the path gets the set, but an
     * ascendancy target's path, a keystone and a jewel socket stay main-tree nodes (PoB); a main allocation from a weapon-set node makes that node's
     * branch main again (PoB's "Normal allocation through a weapon-set branch promotes that branch back to normal pathing"); a multiple-choice option
     * replaces the other option of its parent. Returns the nodes added ([] when nothing could be taken).
     */
    function allocate(model, state, target, found, ws) {
        ws = isSet(ws) ? ws : 0;
        const p = found && (found.ws || 0) === ws ? found : paths(model, state, ws);
        if (blockedReason(model, state, target, ws, p)) return [];
        const path = pathTo(model, state, target, p);
        if (!path || path.length === 0) return [];
        const mode = modes(state);
        const m = model.nodes.get(target);
        const set = ws > 0 && !(m && m.asc) ? ws : 0;
        if (set === 0) {
            const root = p.prev.get(path[path.length - 1]);
            if (root != null && modeOf(state, root) > 0) for (const id of branchToMain(model, state, root)) mode.delete(id);
        }
        // a Weapon Mastery goes to its weapon set, in the place of the one that set had
        const mastery = m && m.setMastery ? masterySet(model, state, m, ws) : 0;
        const replaced = mastery ? masteryOf(model, state, mastery) : null;
        if (replaced) { state.alloc.delete(replaced); mode.delete(replaced); }
        for (const id of path) {
            state.alloc.add(id);
            if (id === target && mastery) mode.set(id, mastery);
            else if (set && canBeWeaponSet(model.nodes.get(id))) mode.set(id, set);
            else mode.delete(id);
        }
        if (m && m.choiceParent) {
            for (const id of [...state.alloc]) {
                const o = model.nodes.get(id);
                if (id !== target && o && o.choiceParent === m.choiceParent) { state.alloc.delete(id); mode.delete(id); }
            }
            prune(model, state);
        }
        return path;
    }

    /**
     * Which allocated nodes are still connected: walked from the class start and the ascendancy start through allocated nodes by the path rules
     * (PoB's FindStartFromNode); then any node whose unlock constraint no longer holds goes, and the walk is done again until nothing changes.
     * Weapon sets (T108, PoB's CanPathThroughAllocMode): a main-tree node is connected through main-tree nodes only; a weapon-set node through the
     * main tree's connected nodes and its own set's - the third set's only while the node that gives it is taken, so they go with it.
     */
    function connected(model, state) {
        const cls = model.classes[state.classIndex];
        const starts = [];
        if (cls && cls.startId && state.alloc.has(cls.startId)) starts.push(cls.startId);
        const asc = cls && state.ascId ? cls.ascendancies.find(a => a.id === state.ascId) : null;
        if (asc && asc.startId && state.alloc.has(asc.startId)) starts.push(asc.startId);
        const walk = (seen, queue, k) => {
            for (let head = 0; head < queue.length; head++) {
                const m = model.nodes.get(queue[head]);
                for (const other of m.links) {
                    if (seen.has(other) || !state.alloc.has(other) || modeOf(state, other) !== k) continue;
                    if (!canStep(model, state, m, model.nodes.get(other), true)) continue;
                    seen.add(other);
                    queue.push(other);
                }
            }
        };
        const main = new Set(starts);
        walk(main, [...starts], 0);
        const keep = new Set(main);
        for (let k = 1; k <= setCount(model, state); k++) {
            const seen = new Set(main);
            walk(seen, [...main], k);
            for (const id of seen) keep.add(id);
        }
        return keep;
    }

    /** Removes every allocated node no longer connected (and those whose unlock constraint fell). Returns the ids removed. */
    function prune(model, state) {
        const removed = [];
        for (;;) {
            const keep = connected(model, state);
            let changed = false;
            for (const id of [...state.alloc]) {
                if (!keep.has(id)) { state.alloc.delete(id); if (state.mode) state.mode.delete(id); if (state.choice) state.choice.delete(id); removed.push(id); changed = true; }
            }
            if (!changed) return removed;
        }
    }

    /** Removes `target` and every node that hangs on it (DeallocNode). A start is never removed. Returns the ids removed, the target first. */
    function deallocate(model, state, target) {
        const m = model.nodes.get(target);
        if (!m || !state.alloc.has(target) || m.kind === 'classStart' || m.kind === 'ascStart') return [];
        state.alloc.delete(target);
        if (state.mode) state.mode.delete(target);
        if (state.choice) state.choice.delete(target); // a version picked goes with its node: taken again, it is picked again
        return [target, ...prune(model, state)];
    }

    /** What removing `target` would take with it, without changing the build (the hover's preview on an allocated node). */
    function wouldRemove(model, state, target) {
        // the picks too: a Warband's nodes stay open only while its version is picked (unlocked)
        const copy = { classIndex: state.classIndex, ascId: state.ascId, alloc: new Set(state.alloc), mode: new Map(state.mode || []), choice: new Map(state.choice || []) };
        return deallocate(model, copy, target);
    }

    /**
     * The points spent (PoB's CountAllocNodes): the main tree's allocated nodes and the ascendancy's, never a start, a free node (isFree) or - for
     * the ascendancy - a multiple-choice option.
     * CLAUDE-CHOICE(tree-free-nodes): a node is free when GGG's data says isFree (T110, his "Sanguimancy, just on the Blood Mage ... just doesn't
     * consume a point"; PoB's isFreeAllocate) - no list of names | IMPLIES: 0.5.2 flags three: Sanguimancy (Blood Mage), Smith's Masterwork
     * (Smith of Kitava) and Sacred Unity (Spirit Walker) - all three cost 0 here; a node GGG flags on launch day is free by itself.
     */
    // CLAUDE-CHOICE(tree-granted-points): the points an allocated node grants are read from its stat lines matching "Grants N Passive Skill
    // Point(s)" (0.5.0 / 0.5.2: "Grants 1 Passive Skill Point" - Druid1 Passive Point x2, Ranger3 Passive Points x2; "Grants 4 Passive Skill Points"
    // - Path of the Sorceress, Path of the Warrior) and added to the points he has | IMPLIES: Weapon Master's "100 Passive Skill Points become
    // Weapon Set Skill Points" is not counted; a grant GGG words differently in 1.0 is not counted until this pattern is changed.
    const GRANTS = /^Grants (\d+) Passive Skill Points?$/i;

    /** The passive points a node grants (its stat lines as the class shows them). */
    function grantedBy(model, state, id) {
        const v = viewIn(model, state, id); // 1.0: Path Seeker's "Path of the Sorceress" grants its 4 points once picked
        let n = 0;
        for (const line of v ? v.stats : []) for (const part of line.split('\n')) {
            const g = GRANTS.exec(part.trim());
            if (g) n += parseInt(g[1], 10);
        }
        return n;
    }

    /**
     * { spent, asc, granted, main, ws1, ws2, ws3, sets, toSets }: spent = every main-tree node counted (PoB's "used"); main = those on no weapon set;
     * ws1 / ws2 / ws3 = each weapon set's nodes (PoB's weaponSet1Used / weaponSet2Used); sets = how many weapon sets the build has; toSets = the
     * Passive Skill Points its nodes turn into Weapon Set points (GGG's weaponPassivePointsGranted: Manifold Master 6, the Witchhunter's Weapon Master 100).
     * CLAUDE-CHOICE(tree-weapon-set-count): the main points are the main-tree nodes on no weapon set, of (level - 1) + the quest points + granted
     * (the brief's sum); each weapon set's nodes are "x of N", N the Weapon set points box | IMPLIES: PoB's own count differs - it shows (all
     * nodes - the smaller set's) of (99 + N + extra), so unspent weapon-set points can go on the main tree there and not here; a set past N is
     * amber here and never charged to the main points.
     */
    function counts(model, state) {
        let spent = 0, asc = 0, granted = 0, main = 0, ws1 = 0, ws2 = 0, ws3 = 0, toSets = 0;
        for (const id of state.alloc) {
            const m = model.nodes.get(id);
            if (m) { granted += grantedBy(model, state, id); toSets += +m.raw.weaponPassivePointsGranted || 0; }
            if (!m || m.kind === 'classStart' || m.kind === 'ascStart' || m.raw.isFree) continue;
            if (m.asc) { if (!m.raw.isMultipleChoiceOption) asc++; continue; }
            spent++;
            const k = modeOf(state, id);
            if (k === 1) ws1++; else if (k === 2) ws2++; else if (k === 3) ws3++; else main++;
        }
        return { spent, asc, granted, main, ws1, ws2, ws3, sets: setCount(model, state), toSets };
    }

    /**
     * What the points allow: `have` the passive points ((level - 1) + quest + granted; null when the level is not read), `N` the Weapon set points box.
     * { perSet: each weapon set's points, main: what the main tree may spend (null: not known), used: the passive points turned into set points }.
     * CLAUDE-CHOICE(tree-converted-points): a node that turns Passive Skill Points into Weapon Set points (Manifold Master: 6) adds them to every set's
     * "of N"; one leaves the main tree's "of Y" only once a set spends past its own N | IMPLIES: with 24 set points and Manifold Master each set reads
     * "of 30", and the main tree loses a point for each one the fullest set takes past 24 - a converted point no set uses still counts on the main tree.
     */
    function budget(n, have, N) {
        const turned = have === null ? n.toSets : Math.min(n.toSets, Math.max(0, have));
        const used = Math.max(0, Math.min(turned, Math.max(n.ws1, n.ws2, n.ws3) - N));
        return { perSet: N + turned, main: have === null ? null : have - used, used };
    }

    /**
     * Where a weapon set's points are (Dillon 12-16 21:02 UTC: "have the ability to highlight weapon set points and where they're being used"): its
     * branches - the set's nodes linked to each other - biggest first: { ids, points, from: the node of the main tree (or start) it leaves from,
     * notables: [{ id, name }], small: ["3x Attribute", ...] }.
     */
    function setBranches(model, state, ws) {
        const mine = new Set([...state.alloc].filter(id => modeOf(state, id) === ws && !model.nodes.get(id).setMastery));
        const list = [], seen = new Set();
        for (const first of mine) {
            if (seen.has(first)) continue;
            const ids = [first];
            seen.add(first);
            let from = null;
            for (let h = 0; h < ids.length; h++) for (const o of model.nodes.get(ids[h]).links) {
                if (mine.has(o)) { if (!seen.has(o)) { seen.add(o); ids.push(o); } }
                else if (!from && state.alloc.has(o) && modeOf(state, o) === 0 && !model.nodes.get(o).asc) from = o;
            }
            const notables = [], small = new Map();
            for (const id of ids) {
                const name = viewIn(model, state, id).name || 'Passive';
                if (model.nodes.get(id).kind === 'notable') notables.push({ id, name }); else small.set(name, (small.get(name) || 0) + 1);
            }
            const start = from && model.nodes.get(from);
            list.push({ ids, points: ids.filter(id => !model.nodes.get(id).raw.isFree).length, notables,
                        small: [...small].sort((a, b) => b[1] - a[1]).map(([name, n]) => (n > 1 ? n + 'x ' : '') + name),
                        from: start ? { id: from, name: start.kind === 'classStart' ? 'the class start' : viewIn(model, state, from).name || 'the main tree' } : null });
        }
        return list.sort((a, b) => b.points - a.points);
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // Undo and redo (T105): the page keeps a list of what the build was before each change
    // ---------------------------------------------------------------------------------------------------------------------------------------

    /** The build as a plain value (class, ascendancy, nodes, weapon sets) - nothing shared with the live state. */
    function snapshot(state) {
        return { classIndex: state.classIndex, ascId: state.ascId, alloc: [...state.alloc], mode: [...(state.mode || new Map())], choice: [...(state.choice || new Map())] };
    }

    function fromSnapshot(s) {
        return { classIndex: s.classIndex, ascId: s.ascId, alloc: new Set(s.alloc), mode: new Map(s.mode || []), choice: new Map(s.choice || []) };
    }

    /**
     * CLAUDE-CHOICE(tree-undo-depth): the last 200 changes can be undone, while the page is open (not kept in the file) | IMPLIES: an app restart
     * starts a new history; the 201st change back is gone.
     */
    function history(limit) { return { past: [], future: [], limit: limit || 200 }; }

    /** Before a change: what it was goes on the undo list; the redo list is emptied (a new change, as in every editor). */
    function record(h, before) {
        h.past.push(before);
        if (h.past.length > h.limit) h.past.shift();
        h.future.length = 0;
    }

    /** Undo: the last value back (null when there is none); `now` goes on the redo list. */
    function undo(h, now) {
        if (h.past.length === 0) return null;
        h.future.push(now);
        return h.past.pop();
    }

    function redo(h, now) {
        if (h.future.length === 0) return null;
        h.past.push(now);
        return h.future.pop();
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // .build files (T106): GGG's own build format - "a single Build object" (pathofexile.com/developer/docs/game, Build Planner): "name",
    // "author", "ascendancy", "passives", "skills" at the top of the file, NO "Build" wrapper.
    // T115 (Dillon 12-10 16:11 UTC: "getting this error can we check against how .build files are made in path of building as this isnt
    // working?"): the game refused a file written with the wrapper - "Failed to load build plan '...': : 'name' field must exist, and be of
    // non-zero length" (the empty place between the two colons is the file's top level; VERIFIED from the game's own strings, where the error
    // reads "{}: {}" - place, then message). The wrapper was copied from his Twisters file, an older layout; a file with it is still READ here.
    // ---------------------------------------------------------------------------------------------------------------------------------------

    /**
     * The class (and ascendancy) a name stands for: an ascendancy id ("Huntress2", the .build's "ascendancy"), an ascendancy's name ("Blood Mage",
     * the game log's brackets) or a class's name ("Witch"); null when the tree has none by that name.
     */
    function classOf(model, text) {
        const t = String(text || '').trim();
        if (!t) return null;
        const low = t.toLowerCase();
        for (const c of model.classes) for (const a of c.ascendancies) if (a.id === t) return { classIndex: c.index, ascId: a.id };
        for (const c of model.classes) for (const a of c.ascendancies) if (a.name && a.name.toLowerCase() === low) return { classIndex: c.index, ascId: a.id };
        for (const c of model.classes) if (c.name && c.name.toLowerCase() === low) return { classIndex: c.index, ascId: null };
        return null;
    }

    /**
     * A .build read: its class and ascendancy (from "ascendancy"), its passives as kept entries (GGG's string ids mapped to data.json's keys by the
     * node's "id"), the ids this tree does not have, its name and skills. { error } when it is not a .build.
     */
    /** The Build object of a file: the file itself (GGG's layout), or its "Build" (the older layout of his Twisters file); null when neither. */
    function buildOf(obj) {
        if (!obj || typeof obj !== 'object' || Array.isArray(obj)) return null;
        if (obj.Build && typeof obj.Build === 'object' && !Array.isArray(obj.Build)) return obj.Build;
        return ['name', 'ascendancy', 'passives', 'skills'].some(k => k in obj) ? obj : null;
    }

    function fromBuild(model, obj, classIndex) {
        const b = buildOf(obj);
        if (!b) return { error: 'not a .build file (no "name", "ascendancy", "passives" or "skills" in it)' };
        let who = classOf(model, b.ascendancy);
        // T126 (VERIFIED in his game 12-11): a build with no ascendancy has no "ascendancy" line, so the file does not say its class: the one whose start
        // its passives hang on; two classes sharing a start (the Mercenary and the Duelist) - the one on the page, else the first.
        if (!who && !String(b.ascendancy || '').trim()) {
            const c = classByStart(model, (Array.isArray(b.passives) ? b.passives : []).map(p => model.bySid.get(String(p && typeof p === 'object' ? p.id : p))), classIndex);
            if (c !== null) who = { classIndex: c, ascId: null };
        }
        const list = [], missing = [];
        for (const p of Array.isArray(b.passives) ? b.passives : []) {
            const sid = p && typeof p === 'object' ? String(p.id) : String(p);
            const ws = p && typeof p === 'object' ? +p.weapon_set || 0 : 0;
            const id = model.bySid.get(sid);
            // CLAUDE-CHOICE(tree-build-choice-read): a passive named by a version's own id ("AscendancyDuelist1StyleSelection2Choice1") is read
            // as its node with that version picked; the .build written here names the node only (how GGG's own files keep a picked version is not
            // known - no file with one has been seen) | IMPLIES: a picked version is kept in the app's own file, not in a saved .build; the game
            // will ask for it again when the .build is loaded there.
            const asChoice = !id && model.byChoiceSid ? model.byChoiceSid.get(sid) : null;
            if (asChoice) { list.push({ id: asChoice.node, choice: asChoice.key }); continue; }
            if (!id) { missing.push(sid); continue; }
            const pick = p && typeof p === 'object' && model.nodes.get(id).variants ? pickNamed(model, id, p.additional_text) : null;
            if (!isSet(ws) && !pick) { list.push(id); continue; }
            const e = { id };
            if (isSet(ws)) e.weapon_set = ws;
            if (pick) e.choice = pick;
            list.push(e);
        }
        return { classIndex: who ? who.classIndex : null, ascId: who ? who.ascId : null, ascendancy: String(b.ascendancy || ''), name: String(b.name || ''),
                 entries: list, missing, skills: Array.isArray(b.skills) ? b.skills : [] };
    }

    /**
     * CLAUDE-CHOICE(tree-pick-note): a version picked on a node (Lessons in War: Redblade) is written as that passive's note, "Pick: Redblade" - GGG's
     * format has no field for it - and read back from it | IMPLIES: the game's hover on that node says which to pick; a note of another kind the file
     * already had on the node is left alone.
     */
    const PICK = 'Pick: ';
    function pickNamed(model, id, text) {
        const t = String(text || '');
        if (!t.startsWith(PICK)) return null;
        const c = (choices(model, id) || []).find(x => x.name === t.slice(PICK.length));
        return c ? c.key : null;
    }
    function pickNote(model, id, key) {
        const c = (choices(model, id) || []).find(x => x.key === String(key));
        return c && c.name ? PICK + c.name : null;
    }

    /** The class whose start the nodes (ids) hang on: the one reaching the most of them through each other; null when none does. */
    function classByStart(model, ids, preferred) {
        const mine = new Set(ids.filter(Boolean));
        let best = null, most = 0;
        for (const c of playableClasses(model)) {
            const seen = new Set([c.startId]), queue = [c.startId];
            for (let h = 0; h < queue.length; h++) for (const o of model.nodes.get(queue[h]).links) if (mine.has(o) && !seen.has(o)) { seen.add(o); queue.push(o); }
            const n = seen.size - 1;
            if (n > most || (n === most && n > 0 && c.index === preferred)) { most = n; best = c.index; }
        }
        return best;
    }

    /**
     * The build as a .build, always in GGG's layout (the Build object at the top, T115): `kept` (the file loaded, or null) with its name,
     * ascendancy and passives set from the tree - every other field of its Build object and the fields' order as they were (skills, author and
     * anything GGG adds); a file loaded in the older "Build" layout is written without the wrapper. A new file has "name", "ascendancy" and
     * "passives", in GGG's order. The passives keep the file's order, new ones after. Returns { file, skipped: allocated nodes with no string id
     * (not written) }.
     * CLAUDE-CHOICE(build-author): "author" is the loaded file's when it has one; a new file, or an empty one, has no "author" (GGG's is optional,
     * "?string") | IMPLIES: the app never writes a name of its own there, and never an empty string the game might refuse.
     * CLAUDE-CHOICE(build-no-empty-skills): a new file has no "skills" (GGG's is optional); a loaded file's "skills" are kept as they are.
     * CLAUDE-CHOICE(build-keep-missing): a passive this tree does not have stays in the file where it was | IMPLIES: a build from another tree
     * version loses nothing when saved again; such ids are listed as missing on every load.
     * T126 (Dillon 12-11, his picture of the game's list and "that worked"): with "No ascendancy" the file has no "ascendancy" line - the game loads
     * that, and refuses the class's name and "" (this replaces build-no-ascendancy, which wrote the class's name).
     * 12-16: a passive's other fields in the loaded file (its level range, its note) stay when the tree is saved again; before, they were dropped.
     */
    function toBuild(model, state, kept, name) {
        const old = JSON.parse(JSON.stringify(buildOf(kept) || {}));
        const b = {};
        for (const k of Object.keys(old)) b[k] = old[k];
        for (const [k, v] of [['name', ''], ['ascendancy', ''], ['passives', []]]) if (!(k in b)) b[k] = v;
        if (name != null) b.name = String(name);
        if ('author' in b && (b.author == null || String(b.author) === '')) delete b.author;
        if (state.ascId) b.ascendancy = state.ascId; else delete b.ascendancy;
        const wanted = new Map(), skipped = [];
        for (const id of state.alloc) {
            const m = model.nodes.get(id);
            if (!m || m.kind === 'classStart' || m.kind === 'ascStart') continue;
            if (!m.sid) { skipped.push(id); continue; }
            const ws = modeOf(state, id), pick = choiceOf(state, id);
            const e = { id: m.sid };
            if (ws) e.weapon_set = ws;
            const note = pick && pickNote(model, id, pick);
            if (note) e.additional_text = note;
            wanted.set(m.sid, Object.keys(e).length > 1 ? e : m.sid);
        }
        const passives = [];
        for (const p of Array.isArray(old.passives) ? old.passives : []) {
            const sid = p && typeof p === 'object' ? String(p.id) : String(p);
            if (wanted.has(sid)) { passives.push(keptPassive(p, wanted.get(sid))); wanted.delete(sid); }
            else if (!model.bySid.has(sid)) passives.push(p);
        }
        for (const e of wanted.values()) passives.push(e);
        b.passives = passives;
        if ('skills' in b && !Array.isArray(b.skills)) delete b.skills;
        return { file: b, skipped };
    }

    /** A passive of the loaded file (`p`) as the tree now has it (`now`): its weapon set from the tree, every other field as it was. */
    function keptPassive(p, now) {
        if (!p || typeof p !== 'object') return now;
        const q = { ...p }, ws = typeof now === 'object' ? now.weapon_set || 0 : 0, note = typeof now === 'object' ? now.additional_text : null;
        if (ws) q.weapon_set = ws; else if (+q.weapon_set) delete q.weapon_set;
        if (note && (!q.additional_text || String(q.additional_text).startsWith(PICK))) q.additional_text = note;
        else if (!note && String(q.additional_text || '').startsWith(PICK)) delete q.additional_text;
        return Object.keys(q).length > 1 ? q : String(q.id);
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // A Path of Building tree as a .build's passives (Dillon 12-16 21:02 UTC: "I want to build a build importer to import your build directly into
    // the game"). The app reads the PoB build (Core's PobBuild); this maps its tree: node numbers -> GGG's string ids, as PoB's own .build export
    // does (BuildExportPoE2.lua, MIT: id = the node's string id, weapon_set = allocMode 1 / 2 / 3).
    // ---------------------------------------------------------------------------------------------------------------------------------------

    /**
     * `spec`: { nodes: [numbers], sets: { 1: [...], 2: [...], 3: [...] }, picks: { node: effect }, str / dex / int: [numbers], notes: { node: text },
     * cls / asc: the names PoB wrote }. Returns { classIndex, ascId, entries (for the tree), passives (for the file), missing: [numbers], counts }.
     * CLAUDE-CHOICE(import-every-node): every node the PoB tree has is written to the file, also one not linked to the rest (a jewel can allocate it),
     * in order outwards from the class start | IMPLIES: the tree page leaves such a node out when the build is shown there, and says so; the file has it.
     * CLAUDE-CHOICE(import-attribute-note): an attribute node PoB has set to Strength, Dexterity or Intelligence gets that word as its note | IMPLIES:
     * GGG's format has no field for the pick; the game shows the note on the node.
     */
    function fromPob(model, spec, preferred) {
        const ids = (spec.nodes || []).map(String);
        const own = ids.filter(id => model.nodes.has(id));
        let who = classOf(model, spec.ascId) || classOf(model, spec.asc);
        if (!who) {
            const n = own.map(id => model.nodes.get(id)).find(m => m.asc && m.kind !== 'ascStart');
            if (n) who = classOf(model, n.asc);
        }
        if (!who) who = classOf(model, spec.cls);
        if (!who) { const c = classByStart(model, own, preferred); if (c !== null) who = { classIndex: c, ascId: null }; }
        const classIndex = who ? who.classIndex : null, ascId = who ? who.ascId : null;
        const mode = new Map();
        for (const k of [1, 2, 3]) for (const id of (spec.sets && spec.sets[k]) || []) mode.set(String(id), k);
        const takes = new Set(own.filter(id => { const m = model.nodes.get(id); return m.kind !== 'classStart' && m.kind !== 'ascStart' && m.kind !== 'mastery' && m.sid; }));
        // the masteries PoB keeps no weapon set for: the first set without one
        const masteries = [...takes].filter(id => model.nodes.get(id).setMastery);
        const used = new Set(masteries.map(id => mode.get(id)).filter(Boolean));
        const guessed = [];
        for (const id of masteries) if (!mode.has(id)) { let k = 1; while (used.has(k)) k++; if (k <= 3) { used.add(k); mode.set(id, k); guessed.push({ id, set: k }); } }
        // outwards from the starts, then whatever hangs on nothing
        const order = [], seen = new Set();
        const cls = classIndex !== null ? model.classes[classIndex] : null;
        const asc = cls && ascId ? cls.ascendancies.find(a => a.id === ascId) : null;
        const queue = [cls && cls.startId, asc && asc.startId].filter(Boolean);
        for (const id of queue) seen.add(id);
        for (let h = 0; h < queue.length; h++) {
            if (takes.has(queue[h])) order.push(queue[h]);
            for (const o of model.nodes.get(queue[h]).links) if (takes.has(o) && !seen.has(o)) { seen.add(o); queue.push(o); }
        }
        for (const id of takes) if (!seen.has(id)) order.push(id);
        const word = new Map();
        for (const [list, w] of [[spec.str, 'Strength'], [spec.dex, 'Dexterity'], [spec.int, 'Intelligence']]) for (const id of list || []) word.set(String(id), w);
        const entries = [], passives = [], counts = { main: 0, ws1: 0, ws2: 0, ws3: 0, asc: 0 };
        for (const id of order) {
            const m = model.nodes.get(id);
            const ws = canBeWeaponSet(m) ? mode.get(id) || 0 : 0;
            const key = spec.picks && spec.picks[id] != null && m.variants && m.variants.some(v => v.key === String(spec.picks[id])) ? String(spec.picks[id]) : null;
            const e = { id };
            if (ws) e.weapon_set = ws;
            if (key) e.choice = key;
            entries.push(Object.keys(e).length > 1 ? e : id);
            const p = { id: m.sid };
            if (ws) p.weapon_set = ws;
            const note = [key && pickNote(model, id, key), word.get(id), spec.notes && spec.notes[id]].filter(Boolean).join('\n');
            if (note) p.additional_text = note;
            passives.push(Object.keys(p).length > 1 ? p : m.sid);
            if (m.raw.isFree) continue;
            if (m.asc) { if (!m.raw.isMultipleChoiceOption) counts.asc++; } else if (ws) counts['ws' + ws]++; else counts.main++;
        }
        return { classIndex, ascId, entries, passives, missing: ids.filter(id => !model.nodes.has(id)), counts, guessed };
    }

    /** The .build object of an imported build: GGG's fields in GGG's order, none of them empty. */
    function importFile(name, ascId, passives, skills, slots) {
        const b = { name: String(name) };
        if (ascId) b.ascendancy = ascId;
        b.passives = passives;
        if (skills && skills.length) b.skills = skills;
        if (slots && slots.length) b.inventory_slots = slots;
        return b;
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // Search
    // ---------------------------------------------------------------------------------------------------------------------------------------

    function words(query) {
        return String(query || '').toLowerCase().split(/\s+/).filter(w => w.length > 0);
    }

    /** The nodes with every word of the query in their name or lines (as the class shows them); masteries and hidden nodes are not searched. */
    function search(model, state, query) {
        const want = words(query);
        const found = [];
        if (want.length === 0) return found;
        for (const [id, m] of model.nodes) {
            if (m.kind === 'mastery' || m.kind === 'classStart' || m.placeholder || !unlocked(model, state, m)) continue;
            if (m.asc && m.asc !== state.ascId) continue; // only the build's ascendancy is on the tree
            const v = viewIn(model, state, id);
            const text = (v.name + '\n' + v.stats.join('\n')).toLowerCase();
            if (want.every(w => text.includes(w))) found.push(id);
        }
        return found;
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // The summary (T98): everything allocated added up
    // ---------------------------------------------------------------------------------------------------------------------------------------

    const NUMBER = /\d+(?:\.\d+)?/g;

    /**
     * A line's numbers taken out for adding up, the rest kept as its words.
     * CLAUDE-CHOICE(tree-summary-condition-numbers): a number that is part of a condition - after "per", "past", "within", "least", "than", "below",
     * "above", "over", "every", "last", "for", or before "second(s)" / "metre(s)" - stays in the words and is never added | IMPLIES: two "10%
     * increased Damage if you've consumed a Frenzy Charge in the past 8 seconds" read "20% ... in the past 8 seconds" (before T120: "16 seconds");
     * the same line with another number of seconds is its own total; a line whose only numbers are such goes under Unique effects.
     */
    const LITERAL_BEFORE = /\b(?:per|past|within|least|than|below|above|over|every|last|for)\s+$/i;
    const LITERAL_AFTER = /^\s*(?:seconds?|metres?)\b/i;
    function templateOf(text) {
        const numbers = [];
        const template = text.replace(NUMBER, (n, at) => {
            if (LITERAL_BEFORE.test(text.slice(Math.max(0, at - 10), at)) || LITERAL_AFTER.test(text.slice(at + n.length, at + n.length + 10))) return n;
            numbers.push(n);
            return '#';
        });
        return { template, numbers };
    }

    /**
     * Everything allocated (the ascendancy's nodes too), added up. Dillon 12-10 04:3x: "let's say you take like 4 nodes that say increase spell
     * damage ... just do the math to add them together. And then maybe like add a unique effects section if it's kind of like a weird one".
     * CLAUDE-CHOICE(tree-summary-sums): a line's numbers are taken out ("#" in their place); lines with the same words are one total, each number
     * position summed, with how many nodes gave it; a line with no number, and every line of a keystone, goes under Unique effects with the
     * node's name - his T98 as CLAUDE'S READING | IMPLIES: "+5 to any Attribute" x 3 reads "+15 to any Attribute (3 nodes)"; "Adds 3 to 5 Fire
     * Damage" twice reads "Adds 6 to 10 Fire Damage"; a sign stays with the words, so "10% increased" and "10% reduced" never add; a keystone's
     * numbers are never added to anything; a stat holding several lines is summed line by line; a line's singular and plural
     * ("Grants 1 Passive Skill Point" / "Grants 4 Passive Skill Points") are one total, shown plural when it is not 1.
     * Returns { totals: [{ text, nodes, template }], unique: [{ text, from }], nodes } - totals by most nodes, then by text.
     */
    function summary(model, state) {
        const totals = new Map(), unique = [];
        let counted = 0;
        for (const id of state.alloc) {
            const m = model.nodes.get(id);
            if (!m || m.kind === 'classStart' || m.kind === 'ascStart') continue;
            const v = viewIn(model, state, id);
            if (!v || v.stats.length === 0) continue;
            counted++;
            // A keystone's lines stay whole (one effect); any other stat holding several lines is summed line by line.
            const lines = m.kind === 'keystone' ? v.stats : v.stats.flatMap(l => l.split('\n'));
            for (const line of lines) {
                const text = line.trim();
                if (!text) continue;
                const { template, numbers } = templateOf(text);
                if (m.kind === 'keystone' || numbers.length === 0) { unique.push({ text, from: v.name, id }); continue; }
                // One total for a line's singular and plural ("Grants 1 Passive Skill Point" / "Grants 4 Passive Skill Points"): the key drops each
                // word's closing "s"; the plural is shown once the total is not 1.
                const key = template.toLowerCase().replace(/s\b/g, '');
                const t = totals.get(key) || { template, plural: null, sums: numbers.map(() => 0), nodes: new Set() };
                if (numbers.length === t.sums.length) numbers.forEach((n, i) => { t.sums[i] += parseFloat(n); });
                if (!numbers.every(n => parseFloat(n) === 1) && !t.plural) t.plural = template;
                t.nodes.add(id);
                totals.set(key, t);
            }
        }
        const fmt = (x) => String(Math.round(x * 100) / 100);
        const list = [...totals.values()].map(t => {
            const one = t.sums.every(x => x === 1);
            // With no plural seen ("Grants 1 Passive Skill Point" twice), a closing capitalised word gets its "s" once the total is not 1.
            const shown = one ? t.template : t.plural || t.template.replace(/(\b[A-Z][a-z]*[^s\W])$/, '$1s');
            let i = 0;
            return { template: t.template, nodes: t.nodes.size, text: shown.replace(/#/g, () => fmt(t.sums[i++])), values: t.sums.slice(), ids: [...t.nodes] };
        });
        list.sort((a, b) => b.nodes - a.nodes || a.text.localeCompare(b.text));
        return { totals: list, unique, nodes: counted };
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // T120: the summary sorted by kind. Dillon 12-11 02:41 UTC: "so it would say like Increased Damage 300% in smaller text it will say (120%
    // Guaranteed, 180% conditional) then hovering over would say which are guranteed and which are conditional and highlight the nodes on the tree
    // contributing, then the same with the different damages so like increased x damage type, increased spell damage, attack speed and cast speed.
    // Then lastly the same with crit chance and crit damage then if we could break the mods into sections that are collapse ... then finally, having
    // grand totals like % increased damage (this would be all increased damage summed like including physical and chaos as 1 number. % increased
    // armor"; and: "attack damage should be there with teh damage types, spell damage. also can we have movespeed, and can you lump skill speed with
    // attackspeed and just call the category attack & Skill speed".
    // ---------------------------------------------------------------------------------------------------------------------------------------

    /** The headlines, in the order shown: [key, what it counts ("Increased <label>"), the section it sits in]. */
    const HEADS = [
        ['allDamage', 'Damage (all kinds)', 'Grand totals'], ['armour', 'Armour', 'Grand totals'], ['evasion', 'Evasion', 'Grand totals'],
        ['energyShield', 'Energy Shield', 'Grand totals'],
        ['damage', 'Damage', 'Damage'], ['attack', 'Attack Damage', 'Damage'], ['spell', 'Spell Damage', 'Damage'], ['physical', 'Physical Damage', 'Damage'],
        ['fire', 'Fire Damage', 'Damage'], ['cold', 'Cold Damage', 'Damage'], ['lightning', 'Lightning Damage', 'Damage'], ['elemental', 'Elemental Damage', 'Damage'],
        ['chaos', 'Chaos Damage', 'Damage'], ['projectile', 'Projectile Damage', 'Damage'], ['melee', 'Melee Damage', 'Damage'], ['area', 'Area Damage', 'Damage'],
        ['otherDamage', 'Other Damage', 'Damage'],
        ['attackSkillSpeed', 'Attack & Skill Speed', 'Speed'], ['castSpeed', 'Cast Speed', 'Speed'], ['movementSpeed', 'Movement Speed', 'Speed'],
        ['critChance', 'Critical Hit Chance', 'Critical'], ['critDamage', 'Critical Damage Bonus', 'Critical'],
    ];
    const DAMAGE_WORDS = ['physical', 'fire', 'cold', 'lightning', 'elemental', 'chaos', 'attack', 'spell', 'projectile', 'melee', 'area'];
    const INCREASED = /^#% (increased|reduced) (.+)$/i;
    const NARROWS = / (?:with|for) (?:Attacks|Attack Damage|Spells|Spell Skills|Spell Damage|Hits)\b/gi;
    const CONDITION = / (?:while|whilst|if|when|against|during|with|for|from|on|in|near|per|after|that|unless|to)\b/i;

    /**
     * Which headlines a total's words feed, or null.
     * CLAUDE-CHOICE(tree-kinds-conditional): a line is conditional when anything follows its subject - "while moving", "if you've Killed Recently",
     * "against Rare or Unique Enemies", "with Spears", "from Equipped Shield", "with Lightning Skills" - and guaranteed when nothing does; "with
     * Attacks", "for Attack Damage", "with Spells" and "with Hits" only narrow the kind and are not conditions; a word before the subject ("Totem
     * Damage", "Spell Damage") is not a condition either | IMPLIES: a weapon's lines ("increased Damage with Spears") count as conditional even on
     * a spear build; "Damage with Hits against Blinded Enemies" is conditional (the "against").
     * CLAUDE-CHOICE(tree-kinds-which): only "#% increased" and "#% reduced" lines are sorted (reduced counts against); a damage line feeds its type
     * (the first of physical, fire, cold, lightning, elemental, chaos, attack, spell, projectile, melee, area its words hold; plain "Damage" is
     * Damage; any other - Totem, Thorns, Hazard, Grenade, Trap, Ballista, Parry, Minion, plain "Damage over Time" - Other Damage) and always the grand total "Damage (all
     * kinds)"; "Attack Speed", "Melee Attack Speed" and "Skill Speed" are Attack & Skill Speed (his name); "Attack and Cast Speed" feeds Attack &
     * Skill Speed and Cast Speed; "Armour and Evasion Rating" feeds both, "Armour, Evasion and Energy Shield" and "Global Defences" all three,
     * "maximum Life, Mana and Energy Shield" Energy Shield (life and mana have no headline); critical damage is "Critical Damage Bonus" (Spell,
     * Thorns and Ballista ones too) | IMPLIES: "Movement Speed Penalty", "Projectile Speed", "Armour Break" and "Energy Shield Recharge Rate" are
     * not counted (they stay under Other lines); a line naming two types ("Attack Cold Damage") is counted once, under its first type in that
     * list (Cold).
     */
    function headsOf(template) {
        const m = INCREASED.exec(template);
        if (!m) return null;
        const reduced = m[1].toLowerCase() === 'reduced';
        const words = m[2].replace(NARROWS, '');
        const c = CONDITION.exec(words);
        const subject = (c ? words.slice(0, c.index) : words).trim().toLowerCase();
        const conditional = !!c;
        let keys = null;
        if (/critical hit chance$/.test(subject)) keys = ['critChance'];
        else if (/critical (?:spell )?damage bonus$/.test(subject)) keys = ['critDamage'];
        else if (/^(?:[\w-]+ )*damage(?: over time)?$/.test(subject)) {
            const type = subject === 'damage' ? 'damage' : DAMAGE_WORDS.find(w => new RegExp('\\b' + w + '\\b').test(subject)) || 'otherDamage';
            keys = [type, 'allDamage'];
        }
        else if (/^(?:melee )?attack speed$|^skill speed$/.test(subject)) keys = ['attackSkillSpeed'];
        else if (subject === 'attack and cast speed') keys = ['attackSkillSpeed', 'castSpeed'];
        else if (subject === 'cast speed') keys = ['castSpeed'];
        else if (subject === 'movement speed') keys = ['movementSpeed'];
        else if (subject === 'global defences' || subject === 'defences') keys = ['armour', 'evasion', 'energyShield'];
        else {
            const DEF = { 'armour': 'armour', 'evasion': 'evasion', 'evasion rating': 'evasion', 'energy shield': 'energyShield', 'maximum energy shield': 'energyShield' };
            const NO_HEAD = ['life', 'maximum life', 'mana', 'maximum mana'];
            const parts = subject.split(/, | and /).map(p => p.trim());
            if (parts.every(p => DEF[p] || NO_HEAD.includes(p)) && parts.some(p => DEF[p])) keys = [...new Set(parts.filter(p => DEF[p]).map(p => DEF[p]))];
        }
        return keys ? { keys, reduced, conditional } : null;
    }

    /**
     * T120: a summary (summary()) sorted into headlines. Returns { sections: [{ name, heads: [head] }], other: [total] }; a head is { key, label,
     * value, guaranteed, conditional, lines: [{ text, nodes, ids, value, conditional }], ids, guaranteedIds, conditionalIds } and only heads with
     * lines are given; "other" holds every total no headline took, in summary()'s order.
     * CLAUDE-CHOICE(tree-kinds-grand-totals): the grand totals are all increased damage (every damage type together, his "including physical and
     * chaos as 1 number"), Armour, Evasion and Energy Shield; the defences sit only there, not again in a section of their own | IMPLIES: his "%
     * increased armor" list may go on - more grand totals are one line each in HEADS.
     */
    function kinds(sum) {
        const heads = new Map(HEADS.map(([key, label, section]) => [key, { key, label, section, value: 0, guaranteed: 0, conditional: 0, lines: [], ids: new Set(), guaranteedIds: new Set(), conditionalIds: new Set() }]));
        const other = [];
        for (const t of sum.totals) {
            const k = headsOf(t.template);
            if (!k) { other.push(t); continue; }
            const value = (k.reduced ? -1 : 1) * (t.values ? t.values[0] : 0);
            for (const key of k.keys) {
                const h = heads.get(key);
                h.value += value;
                if (k.conditional) h.conditional += value; else h.guaranteed += value;
                h.lines.push({ text: t.text, nodes: t.nodes, ids: t.ids || [], value, conditional: k.conditional });
                for (const id of t.ids || []) { h.ids.add(id); (k.conditional ? h.conditionalIds : h.guaranteedIds).add(id); }
            }
        }
        const round = (x) => Math.round(x * 100) / 100;
        const sections = [];
        for (const h of heads.values()) {
            if (h.lines.length === 0) continue;
            h.value = round(h.value); h.guaranteed = round(h.guaranteed); h.conditional = round(h.conditional);
            h.lines.sort((a, b) => (a.conditional - b.conditional) || (b.value - a.value));
            h.ids = [...h.ids]; h.guaranteedIds = [...h.guaranteedIds]; h.conditionalIds = [...h.conditionalIds];
            let s = sections.find(x => x.name === h.section);
            if (!s) sections.push(s = { name: h.section, heads: [] });
            s.heads.push(h);
        }
        return { sections, other };
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------
    // T116: what changed from an older tree. Dillon 12-10 16:06 UTC: "With the skill tree, I'd also love to get the nodes that are changed to get
    // like inking around them." / "And then the last thing with it is any ones that are new also need to get inked." / "Change would be like same
    // name. Like I don't really care if their position changes, but same name, different effect."
    // ---------------------------------------------------------------------------------------------------------------------------------------

    /** A node's own lines as one text (GGG's markup taken out, each line trimmed) - what "the same effect" compares. */
    function linesKey(n) {
        return (n.stats || []).map(s => cleanText(s).split('\n').map(x => x.trim()).join('\n')).join('\n');
    }

    /** A node compared by name: not class starts, ascendancy starts, masteries or GGG's nameless entries. */
    const comparable = (n) => !!(n && n.name && !n.classStartIndex && !n.isAscendancyStart && !n.isMastery);

    /**
     * Every node of the newer tree that is new or changed against an older tree's data.json: Map id -> { kind: 'new' | 'changed', before }.
     * CLAUDE-CHOICE(tree-changes-by-name): his T116 as CLAUDE'S READING - a node whose name no node of the older tree has is New; one whose name
     * is there but whose own lines match none of the older nodes of that name is Changed (a name used by many small nodes - "Spell Damage" - is
     * Changed only when its lines are new for that name); the position is never compared; class starts, ascendancy starts and masteries are not
     * compared; the lines compared are the node's own (data.json "stats"), not a class's override of it | IMPLIES: a node moved but with the same
     * lines is not inked; a renamed node is New; a node only removed in the newer tree has nothing to ink.
     * CLAUDE-CHOICE(tree-changed-before-lines): "before" holds the older tree's lines when that name had one set of lines there (else null), for
     * the hover box | IMPLIES: a Changed notable shows what it said before; a Changed small node whose name had several different lines shows none.
     */
    function changes(model, olderData) {
        const older = new Map(); // name -> Set of lines keys
        const olderLines = new Map(); // name -> the lines of the first node of that name
        for (const id of Object.keys((olderData && olderData.nodes) || {})) {
            const n = olderData.nodes[id];
            if (id === 'root' || !comparable(n)) continue;
            if (!older.has(n.name)) { older.set(n.name, new Set()); olderLines.set(n.name, (n.stats || []).map(cleanText)); }
            older.get(n.name).add(linesKey(n));
        }
        const out = new Map();
        for (const [id, m] of model.nodes) {
            if (m.placeholder || !comparable(m.raw)) continue;
            const was = older.get(m.raw.name);
            if (!was) out.set(id, { kind: 'new', before: null });
            else if (!was.has(linesKey(m.raw))) out.set(id, { kind: 'changed', before: was.size === 1 ? olderLines.get(m.raw.name) : null });
        }
        return out;
    }

    /**
     * The key a build is kept under for one tree: "Witch|Witch1" for the 0.5 trees (the keys his builds already have), "1.0 Witch|Witch1" for a
     * 1.0 tree.
     * CLAUDE-CHOICE(tree-version-keys): each game version keeps its own builds - the version is the tree tag's first two numbers ("1.0" from
     * "1.0.2"), and the 0.5 trees keep the bare keys | IMPLIES: switching between 0.5 and 1.0 shows each one's own nodes; a 1.0.1 tree loads the
     * 1.0.0 tree's builds; nothing kept today is moved or renamed.
     */
    function versionOf(tag) {
        const m = /(\d+)\.(\d+)/.exec(String(tag || ''));
        return m ? m[1] + '.' + m[2] : String(tag || '');
    }
    function buildKey(tag, clsName, ascId) {
        const v = versionOf(tag);
        return (v === '0.5' || !v ? '' : v + ' ') + clsName + '|' + (ascId || '');
    }

    return { build, playableClasses, showsAscendancy, placement, view, viewIn, choiceOf, choices, setChoice, cleanText, fresh, restore, visible, unlocked, canStep, paths, pathTo, allocate, deallocate, wouldRemove, prune, connected, counts, grantedBy, search, summary, words,
             modeOf, canBeWeaponSet, setCount, masteryOf, masterySet, setBranches, budget, fromPob, importFile, classByStart, entries, blockedReason, snapshot, fromSnapshot, history, record, undo, redo, classOf, buildOf, fromBuild, toBuild,
             changes, linesKey, versionOf, buildKey, kinds, headsOf, templateOf };
});
