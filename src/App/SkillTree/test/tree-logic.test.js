// The Skill tree page's pure logic (web/tree-logic.js) against GGG's real data.json. Run: node tree-logic.test.js <path to data.json> [a .build file]
// Prints one line per case and "ALL n CASES PASS" or the failures; exit code 1 on a failure. Not copied to the app's output.
'use strict';
const fs = require('fs');
const path = require('path');
const T = require(path.join(__dirname, '..', 'web', 'tree-logic.js'));

const file = process.argv[2];
if (!file) { console.error('usage: node tree-logic.test.js <data.json>'); process.exit(2); }
const data = JSON.parse(fs.readFileSync(file, 'utf8'));
const model = T.build(data);
let failed = 0, cases = 0;
function check(name, ok, detail) {
    cases++;
    if (!ok) failed++;
    console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? '  - ' + detail : ''}`);
}

// A plain reference search, written apart from the module: steps only between main-tree nodes (no ascendancy node, mastery, class start or node
// with an unlock constraint), from one start node. The points to a node = its distance.
function referenceDistances(startId) {
    const dist = new Map([[startId, 0]]);
    const queue = [startId];
    for (let head = 0; head < queue.length; head++) {
        const id = queue[head];
        const n = data.nodes[id];
        const links = new Set([...(n.out || []), ...(n.in || [])].map(String));
        for (const o of links) {
            const m = data.nodes[o];
            if (!m || o === 'root' || dist.has(o)) continue;
            if (m.ascendancyId || m.isMastery || m.classStartIndex || m.isAscendancyStart || m.unlockConstraint) continue;
            dist.set(o, dist.get(id) + 1);
            queue.push(o);
        }
    }
    return dist;
}

const classes = T.playableClasses(model);
const witch = model.classes.find(c => c.name === 'Witch');
const placed = Object.keys(data.nodes).filter(k => k !== 'root' && typeof data.nodes[k].x === 'number').length;
check('the data reads: every node with a place (data.json less the root)', model.nodes.size === placed && placed > 1000, `${model.nodes.size} of ${Object.keys(data.nodes).length} entries`);
check('the pickers offer the classes with ascendancies', classes.length >= 8, classes.map(c => `${c.name} (${c.ascendancies.map(a => a.name).join(', ')})`).join('; '));
check('the Witch has a start node', !!(witch && witch.startId), witch && `start ${witch.startId} "${data.nodes[witch.startId].name}"`);

// 1. A keystone from the Witch start: the module's points equal the reference distance, for every keystone.
const state = T.fresh(model, witch.index, null);
const ref = referenceDistances(witch.startId);
const found = T.paths(model, state);
const keystones = [...model.nodes.values()].filter(m => m.kind === 'keystone' && !m.asc);
let mismatch = [];
for (const k of keystones) {
    const p = T.pathTo(model, state, k.id, found);
    const r = ref.get(k.id);
    if ((p ? p.length : undefined) !== r) mismatch.push(`${k.raw.name}: ${p ? p.length : 'none'} vs ${r}`);
}
check(`every keystone's points from the Witch start equal the reference distance (${keystones.length} keystones)`, mismatch.length === 0, mismatch.slice(0, 5).join('; '));
const nearest = keystones.filter(k => ref.has(k.id)).sort((a, b) => ref.get(a.id) - ref.get(b.id))[0];
const target = nearest.id;
const want = ref.get(target);
console.log(`      the nearest keystone: ${nearest.raw.name} (${target}), ${want} points`);

// 2. Allocate it: the path is added, every node on it is connected, the points spent = the distance.
const added = T.allocate(model, state, target);
check('allocating the keystone adds its whole path', added.length === want && state.alloc.has(target), `${added.length} nodes added`);
check('the points spent = the distance', T.counts(model, state).spent === want, `spent ${T.counts(model, state).spent}`);
const conn = T.connected(model, state);
check('every allocated node is connected to the start', [...state.alloc].every(id => conn.has(id)));
check('the path never passes another class start or an ascendancy node', added.every(id => !model.nodes.get(id).asc && model.nodes.get(id).kind !== 'classStart'));
check('the keystone again costs nothing (it is allocated)', T.pathTo(model, state, target).length === 0);

// 3. Remove a node in the middle of the path: it and the far side (towards the keystone) go, the near side stays.
const ordered = added.slice().reverse(); // from the start outwards
const midIndex = Math.floor(ordered.length / 2);
const middle = ordered[midIndex];
const preview = T.wouldRemove(model, state, middle);
const removed = T.deallocate(model, state, middle);
const farSide = ordered.slice(midIndex);
check('removing a middle node removes it and the far side', farSide.every(id => removed.includes(id)) && removed.length === farSide.length, `${removed.length} removed, far side ${farSide.length}`);
check('the near side stays allocated', ordered.slice(0, midIndex).every(id => state.alloc.has(id)), `${midIndex} kept`);
check('the hover preview named the same nodes', preview.length === removed.length && preview.every(id => removed.includes(id)));
check('the points spent drop to the near side', T.counts(model, state).spent === midIndex, `spent ${T.counts(model, state).spent}`);
check('the class start is never removed', T.deallocate(model, state, witch.startId).length === 0 && state.alloc.has(witch.startId));

// 4. A node with two ways in: removing one way keeps it (only what is no longer connected goes). The two ways are the reference search's own
// chains, apart from each other, so the module's paths cannot share them.
const ring = referenceDistances(witch.startId);
const prevOf = (id) => { const d = ring.get(id); return model.nodes.get(id).links.find(o => ring.get(o) === d - 1); };
const chain = (id) => { const list = []; for (let at = id; at && at !== witch.startId; at = prevOf(at)) list.push(at); return list; };
let twoWays = null;
for (const [id, d] of ring) {
    if (d < 2) continue;
    const inner = model.nodes.get(id).links.filter(o => ring.get(o) === d - 1);
    for (let i = 0; i < inner.length && !twoWays; i++)
        for (let j = i + 1; j < inner.length && !twoWays; j++) {
            const ca = chain(inner[i]), cb = chain(inner[j]);
            if (ca.every(x => !cb.includes(x))) twoWays = { id, a: inner[i], ca, cb };
        }
    if (twoWays) break;
}
if (twoWays) {
    const loop = T.restore(model, witch.index, null, [...twoWays.ca, ...twoWays.cb, twoWays.id]);
    const all = [...twoWays.ca, ...twoWays.cb, twoWays.id].every(id => loop.alloc.has(id));
    const gone = T.deallocate(model, loop, twoWays.a);
    check('a node with a second way in stays when one way is removed', all && loop.alloc.has(twoWays.id) && gone.length === 1 && gone[0] === twoWays.a,
        `${data.nodes[twoWays.id].name} (${twoWays.id}); removed ${gone.length}`);
} else check('a node with a second way in (none found in the Witch start\'s reach)', false);

// 5. The ascendancy: Infernalist's start allocated, its nodes reachable from it only, counted apart.
const infernalist = witch.ascendancies.find(a => a.name === 'Infernalist');
const asc = T.fresh(model, witch.index, infernalist.id);
check('the ascendancy start is allocated with the class start', asc.alloc.has(infernalist.startId) && asc.alloc.has(witch.startId));
const ascNotables = [...model.nodes.values()].filter(m => m.asc === infernalist.id && m.kind === 'notable');
const ascFound = T.paths(model, asc);
const far = ascNotables.map(m => ({ m, p: T.pathTo(model, asc, m.id, ascFound) })).filter(x => x.p).sort((a, b) => b.p.length - a.p.length)[0];
check('an Infernalist notable is reachable from its start', !!far, far && `${far.m.raw.name}: ${far.p.length} points`);
T.allocate(model, asc, far.m.id);
check('its path stays inside the ascendancy', far.p.every(id => model.nodes.get(id).asc === infernalist.id));
check('ascendancy points are counted apart from the tree\'s', T.counts(model, asc).asc === far.p.length && T.counts(model, asc).spent === 0, JSON.stringify(T.counts(model, asc)));
const otherAsc = [...model.nodes.values()].find(m => m.asc && m.asc !== infernalist.id && m.kind === 'notable');
check('another ascendancy\'s node cannot be reached', T.pathTo(model, asc, otherAsc.id) === null, otherAsc.raw.name + ' (' + otherAsc.asc + ')');
const ascRemoved = T.deallocate(model, asc, far.p[far.p.length - 1]);
check('removing the ascendancy node next to its start removes the rest of that path', ascRemoved.length === far.p.length && T.counts(model, asc).asc === 0, `${ascRemoved.length} removed`);

// 6. A multiple-choice option replaces the other option of its parent (Pathfinder's Brew Concoction).
const ranger = model.classes.find(c => c.name === 'Ranger');
const pathfinder = ranger.ascendancies.find(a => a.name === 'Pathfinder');
// 1.0: Pathfinder's options became versions (6c); the ascendancy with options left is taken (Master at Arms' Traditions of Combat).
const optAsc = model.classes.flatMap(c => c.ascendancies.map(a => ({ c, a }))).find(x => x.a.id === pathfinder.id && [...model.nodes.values()].some(m => m.asc === x.a.id && m.choiceParent))
    || model.classes.flatMap(c => c.ascendancies.map(a => ({ c, a }))).find(x => [...model.nodes.values()].some(m => m.asc === x.a.id && m.choiceParent)) || { c: ranger, a: pathfinder };
const pf = T.fresh(model, optAsc.c.index, optAsc.a.id);
const options = [...model.nodes.values()].filter(m => m.asc === optAsc.a.id && m.choiceParent).reduce((g, m) => ((g[m.choiceParent] = g[m.choiceParent] || []).push(m.id), g), {});
const parent = Object.keys(options).find(k => options[k].length >= 2);
if (parent) {
    const [a, b] = options[parent];
    T.allocate(model, pf, a);
    const hadA = pf.alloc.has(a);
    T.allocate(model, pf, b);
    check('a second option of one choice replaces the first', hadA && pf.alloc.has(b) && !pf.alloc.has(a), `${data.nodes[a].name} -> ${data.nodes[b].name}`);
    check('options are not counted as ascendancy points', T.counts(model, pf).asc === [...pf.alloc].filter(id => model.nodes.get(id).asc && model.nodes.get(id).kind !== 'ascStart' && !model.nodes.get(id).raw.isMultipleChoiceOption).length);
} else check('multiple-choice options (none found)', false);

// 6b. Points granted by a node: allocating Pathfinder's "Path of the Sorceress" ("Grants 4 Passive Skill Points") raises the points he has by 4.
const gr = T.fresh(model, ranger.index, pathfinder.id);
let sorc = [...model.nodes.values()].find(m => m.asc === pathfinder.id && m.raw.name === 'Path of the Sorceress');
let sorcKey = null;
if (!sorc) { // 1.0: "Path of the Sorceress" is a version picked on Path Seeker (isMultipleChoiceVariant), not a node of its own
    sorc = [...model.nodes.values()].find(m => m.asc === pathfinder.id && m.variants && m.variants.some(v => model.overrides[v.key].name === 'Path of the Sorceress'));
    sorcKey = sorc.variants.find(v => model.overrides[v.key].name === 'Path of the Sorceress').key;
}
const grBefore = T.counts(model, gr).granted;
const grPath = T.allocate(model, gr, sorc.id);
if (sorcKey) {
    check('1.0: Path Seeker grants nothing before a version is picked', T.grantedBy(model, gr, sorc.id) === 0, `${T.grantedBy(model, gr, sorc.id)}`);
    T.setChoice(model, gr, sorc.id, sorcKey);
}
const onTheWay = grPath.filter(id => id !== sorc.id).reduce((t, id) => t + T.grantedBy(model, gr, id), 0); // e.g. a "Passive Points" node (+1) on its path
check('allocating "Path of the Sorceress" raises the points granted by its 4 (plus any granted on its path)',
    gr.alloc.has(sorc.id) && T.grantedBy(model, gr, sorc.id) === 4 && T.counts(model, gr).granted - grBefore === 4 + onTheWay,
    `granted ${grBefore} -> ${T.counts(model, gr).granted} (4 from it, ${onTheWay} on the way)`);
const grAfter = T.counts(model, gr).granted;
const granting = [...model.nodes.keys()].filter(id => T.grantedBy(model, gr, id) > 0).map(id => `${model.nodes.get(id).raw.name} +${T.grantedBy(model, gr, id)}`);
// 1.0: a version GGG marks grantedPassivePoints counts once it is picked (Path of the Sorceress here).
const marked = [...model.nodes.values()].filter(m => m.raw.grantedPassivePoints
    || (T.choiceOf(gr, m.id) && model.overrides[T.choiceOf(gr, m.id)].grantedPassivePoints)).length;
check('the grant lines match exactly the nodes GGG marks grantedPassivePoints (not Weapon Master)',
    granting.length === marked && !granting.some(x => x.startsWith('Weapon Master')), granting.join(', '));
const grRemoved = T.deallocate(model, gr, sorc.id);
check('removing it takes its 4 back', grRemoved.length === 1 && T.counts(model, gr).granted === grAfter - 4, `granted ${grAfter} -> ${T.counts(model, gr).granted}`);

// 6c. 1.0's versions (Dillon 12-11 01:25 UTC: "this ascendancy has multiple selections after selecting one node but that doesnt show up"): every
// node with versions offers them, a pick shows on the node, is kept in the saved list and comes back, and goes when the node is removed.
const varNodes = [...model.nodes.values()].filter(m => m.variants && m.variants.length);
if (varNodes.length) {
    check('1.0: the nodes with versions are found, each with 2 or more versions that have a name', varNodes.every(m => {
        const c = T.choices(model, m.id); return c && c.length === m.variants.length && c.length >= 2 && c.every(x => x.name && x.icon); }),
        varNodes.map(m => `${m.raw.name} (${m.variants.length})`).join(', '));
    const lessons = varNodes.find(m => m.raw.name === 'Lessons in War');
    const duelist = model.classes.find(c => c.ascendancies.some(a => a.id === lessons.asc));
    const du = T.fresh(model, duelist.index, lessons.asc);
    T.allocate(model, du, lessons.id);
    const red = lessons.variants.find(v => model.overrides[v.key].name === 'Redblade');
    check('1.0: a version not on the node is refused', T.setChoice(model, du, lessons.id, '999999') === false && T.choiceOf(du, lessons.id) === null);
    check('1.0: picking Redblade on Lessons in War shows it on the node (name and lines)', T.setChoice(model, du, lessons.id, red.key)
        && T.viewIn(model, du, lessons.id).name === 'Redblade' && T.viewIn(model, du, lessons.id).stats.length > 0, T.viewIn(model, du, lessons.id).stats.join(' | '));
    const kept = T.entries(model, du);
    const back = T.restore(model, du.classIndex, du.ascId, JSON.parse(JSON.stringify(kept)));
    check('1.0: the pick is kept in the saved list and comes back', T.choiceOf(back, lessons.id) === red.key, JSON.stringify(kept.filter(e => typeof e === 'object')));
    check('1.0: the pick goes through undo (snapshot)', T.choiceOf(T.fromSnapshot(T.snapshot(du)), lessons.id) === red.key);
    const plainSum = JSON.stringify(T.summary(model, T.restore(model, du.classIndex, du.ascId, [lessons.id])));
    const redSum = JSON.stringify(T.summary(model, du));
    check('1.0: the summary counts the picked version\'s lines, not the plain node\'s', redSum !== plainSum && redSum.length > plainSum.length, `${plainSum.length} -> ${redSum.length} characters`);
    T.deallocate(model, du, lessons.id);
    T.allocate(model, du, lessons.id);
    check('1.0: removing the node drops the pick; taken again it is unpicked', T.choiceOf(du, lessons.id) === null);
    const viaBuild = T.fromBuild(model, { name: 'x', ascendancy: 'Master at Arms', passives: [model.overrides[red.key].id] });
    check('1.0: a .build naming the version\'s own id reads as the node with that version', viaBuild.entries.some(e => e && e.id === lessons.id && e.choice === red.key), JSON.stringify(viaBuild.entries));

    // 6d. The Warbands (Dillon 12-11: "also i clicked this and the nodes coming off it are still the please select vs their actual effects"): the
    // four "Warband: ..." stand-ins give way to the picked Warband's own four nodes on their spots.
    const stands = (model.standIns && model.standIns.get(lessons.id)) || [];
    const mute = lessons.variants.find(v => model.overrides[v.key].name === 'Mutewind');
    check('1.0: Lessons in War has 4 stand-ins, each with a node for every Warband', stands.length === 4 && stands.every(b => lessons.variants.every(v => model.nodes.get(b).standIn.by.has(v.key))),
        stands.map(b => model.nodes.get(b).raw.name).join(', '));
    const wb = T.fresh(model, duelist.index, lessons.asc);
    T.allocate(model, wb, lessons.id);
    const redNodes = stands.map(b => model.nodes.get(b).standIn.by.get(red.key)), muteNodes = stands.map(b => model.nodes.get(b).standIn.by.get(mute.key));
    check('1.0: before a pick the stand-ins show, no Warband node shows, and a stand-in cannot be taken',
        stands.every(b => T.visible(model, wb, b)) && redNodes.every(r => !T.visible(model, wb, r)) && T.allocate(model, wb, stands[0]).length === 0
        && /^Pick a version on Lessons in War/.test(T.blockedReason(model, wb, stands[0], 0) || ''), T.blockedReason(model, wb, stands[0], 0));
    T.setChoice(model, wb, lessons.id, red.key);
    check('1.0: Redblade picked - its 4 nodes show with their own lines, the stand-ins and the other Warbands\' nodes do not',
        redNodes.every(r => T.visible(model, wb, r) && T.viewIn(model, wb, r).stats.length > 0 && !/Select a Warband/.test(T.viewIn(model, wb, r).stats.join(' ')))
        && stands.every(b => !T.visible(model, wb, b)) && muteNodes.every(r => !T.visible(model, wb, r)), redNodes.map(r => T.viewIn(model, wb, r).name).join(', '));
    const took = T.allocate(model, wb, redNodes[0]);
    check('1.0: a Redblade node is taken for 1 point', took.length === 1 && wb.alloc.has(redNodes[0]), `${T.viewIn(model, wb, redNodes[0]).name}: ${took.length}`);
    check('1.0: removing Lessons in War would take the Redblade node with it', T.wouldRemove(model, wb, lessons.id).includes(redNodes[0]));
    const wbBack = T.restore(model, wb.classIndex, wb.ascId, JSON.parse(JSON.stringify(T.entries(model, wb))));
    check('1.0: the Redblade node is kept in the saved list and comes back', wbBack.alloc.has(redNodes[0]) && T.choiceOf(wbBack, lessons.id) === red.key);
    T.setChoice(model, wb, lessons.id, mute.key);
    T.prune(model, wb);
    check('1.0: Mutewind picked instead - the taken node moves to Mutewind\'s node on the same spot', !wb.alloc.has(redNodes[0]) && wb.alloc.has(muteNodes[0]),
        `${T.viewIn(model, wb, redNodes[0]).name} -> ${T.viewIn(model, wb, muteNodes[0]).name}`);
    const toLessons = T.fresh(model, duelist.index, lessons.asc);
    T.allocate(model, toLessons, lessons.id);
    const pathKept = T.entries(model, toLessons); // the path to Lessons in War, as a kept build has it
    const old = T.restore(model, wb.classIndex, wb.ascId, [...pathKept.filter(e => e !== lessons.id), { id: lessons.id, choice: red.key }, stands[1]]);
    check('1.0: a kept build that took a stand-in gets the picked Warband\'s node on its spot', !old.alloc.has(stands[1]) && old.alloc.has(redNodes[1]),
        `${T.viewIn(model, old, stands[1]).name} -> ${T.viewIn(model, old, redNodes[1]).name}`);
    const none = T.restore(model, wb.classIndex, wb.ascId, [...pathKept, stands[1]]);
    check('1.0: ... and loses it with no Warband picked', !none.alloc.has(stands[1]) && none.alloc.has(lessons.id));
}

// 7. Unlock constraints: the Oracle's Unseen Path nodes stay hidden and unreachable until The Unseen Path (5571) is allocated.
const druid = model.classes.find(c => c.name === 'Druid');
const oracle = druid.ascendancies.find(a => a.name === 'Oracle');
const locked = [...model.nodes.values()].filter(m => m.unlock && m.unlock.includes('5571'));
const dr = T.fresh(model, druid.index, oracle.id);
check('the Unseen Path nodes are hidden without it', locked.every(m => !T.visible(model, dr, m.id)), `${locked.length} nodes`);
const drFound = T.paths(model, dr);
check('and cannot be reached', locked.every(m => !drFound.dist.has(m.id)));
const unseen = T.allocate(model, dr, '5571');
const drAfter = T.paths(model, dr);
check('allocating The Unseen Path shows them', unseen.length > 0 && locked.every(m => T.visible(model, dr, m.id)), `path ${unseen.length}`);
check('and some become reachable', locked.some(m => drAfter.dist.has(m.id)), `${locked.filter(m => drAfter.dist.has(m.id)).length} reachable`);

// 8. Class overrides: the Witch's node 1755 shows her override (classes[].overridePairs -> skillOverrides).
const plain = T.view(model, '1755', null), asWitch = T.view(model, '1755', witch.index);
check('a class override changes a node\'s name and lines', plain.name !== asWitch.name && asWitch.overridden, `${plain.name} -> ${asWitch.name}`);

// 9. Search: every word must be in the name or lines; markup is read as its text.
const hits = T.search(model, T.fresh(model, witch.index, null), 'fire damage');
const allHave = hits.every(id => { const v = T.view(model, id, witch.index); const t = (v.name + ' ' + v.stats.join(' ')).toLowerCase(); return t.includes('fire') && t.includes('damage'); });
check('search "fire damage": every match has both words', hits.length > 0 && allHave, `${hits.length} matches`);
check('search reads "[Minion|Minions]" as "Minions"', T.search(model, T.fresh(model, witch.index, null), 'minions deal').length > 0);
check('an empty search matches nothing', T.search(model, state, '   ').length === 0);

// 10. Restore: a saved list keeps only what is still connected.
const saved = [...T.fresh(model, witch.index, null).alloc, ...added];
const back = T.restore(model, witch.index, null, [...saved, '999999', model.nodes.get(otherAsc.id).id]);
check('a restored build keeps its connected nodes and drops the rest', added.every(id => back.alloc.has(id)) && !back.alloc.has(otherAsc.id), `${back.alloc.size} allocated`);

// 10b. GGG's empty entries (no name, icon or link) are never shown or found.
const empties = [...model.nodes.values()].filter(m => m.placeholder);
check('the empty entries are hidden', empties.every(m => !T.visible(model, state, m.id)), empties.length ? `${empties.length} empty entries (${empties.slice(0, 3).map(m => m.id).join(', ')})` : 'this tree has none');

// 12. Which ascendancies show (T102): only those with a name, a start and nodes with lines - read from the data, no list.
const shown = new Map(T.playableClasses(model).flatMap(c => c.ascendancies.map(a => [a.id, a.name])));
const hidden = model.classes.flatMap(c => c.ascendancies).filter(a => !shown.has(a.id));
check('every ascendancy shown has a name and nodes with lines', [...shown.keys()].every(id => {
    const a = model.classes.flatMap(c => c.ascendancies).find(x => x.id === id);
    return a.name && a.withLines > 0;
}), `${shown.size} shown`);
check('every ascendancy hidden lacks a name or lines (0.5.x: Ranger2, Druid3, Witch3b)', hidden.every(a => !a.name || a.withLines === 0),
    hidden.map(a => `${a.id} "${a.name}" ${a.count} nodes, ${a.withLines} with lines`).join('; '));
const renamed = { ...model.classes.find(c => c.name === 'Ranger').ascendancies.find(a => a.id === 'Ranger2') };
check('an unnamed one shows once it has a name and lines (launch day)', !T.showsAscendancy(renamed) && T.showsAscendancy({ ...renamed, name: 'Named Later', withLines: 5 }));

// 13. The ascendancy in the middle (T103): its circle's centre at the tree's centre, its start beside its class's start.
let worst = 0, farthest = 0;
for (const c of T.playableClasses(model)) for (const a of c.ascendancies) {
    const p = T.placement(model, { classIndex: c.index, ascId: a.id, alloc: new Set() });
    const classStart = model.nodes.get(c.startId);
    const r = Math.hypot(p.startX, p.startY);
    const angle = Math.abs(Math.atan2(p.startY, p.startX) - Math.atan2(classStart.y, classStart.x));
    worst = Math.max(worst, Math.abs(r - 1332), angle > Math.PI ? 2 * Math.PI - angle : angle);
    for (const m of model.nodes.values()) if (m.asc === a.id) farthest = Math.max(farthest, Math.hypot(m.x + p.dx, m.y + p.dy));
}
check('every shown ascendancy\'s start lands 1,332 from the centre, on its class start\'s line', worst < 5, `worst ${worst.toFixed(3)}`);
check('every moved ascendancy node lies inside the class starts\' ring (< 1,470)', farthest < 1470, `farthest ${Math.round(farthest)}`);
check('no ascendancy: nothing is moved', T.placement(model, T.fresh(model, witch.index, null)) === null);
const searchAsc = T.search(model, T.fresh(model, witch.index, infernalist.id), 'archon');
check('search finds only the build\'s own ascendancy', searchAsc.every(id => !model.nodes.get(id).asc || model.nodes.get(id).asc === infernalist.id), `${searchAsc.length} matches`);

// 14. The summary (T98).
const linesOf = (id) => T.view(model, id, witch.index).stats;
const smallOne = [...model.nodes.values()].filter(m => !m.asc && m.kind === 'small' && linesOf(m.id).length === 1);
const byTemplate = new Map();
for (const m of smallOne) { const t = linesOf(m.id)[0].replace(/\d+(?:\.\d+)?/g, '#'); if (!byTemplate.has(t)) byTemplate.set(t, []); byTemplate.get(t).push(m.id); }
const four = [...byTemplate.entries()].find(([t, ids]) => ids.length >= 4 && (t.match(/#/g) || []).length === 1);
const fourIds = four[1].slice(0, 4);
const sum4 = fourIds.reduce((t, id) => t + parseFloat(linesOf(id)[0].match(/\d+(?:\.\d+)?/)[0]), 0);
const s4 = T.summary(model, { classIndex: witch.index, ascId: null, alloc: new Set([witch.startId, ...fourIds]) });
const row4 = s4.totals.find(r => r.template === four[0]);
check('4 nodes of one line add up into one total', !!row4 && row4.nodes === 4 && row4.text === four[0].replace('#', String(sum4)), row4 ? `"${row4.text}" (${row4.nodes} nodes)` : 'no row');
const two = [...model.nodes.values()].filter(m => linesOf(m.id).some(l => /Adds \d+ to \d+/.test(l)));
const twoTemplate = new Map();
for (const m of two) for (const l of linesOf(m.id)) if (/Adds \d+ to \d+/.test(l)) { const t = l.replace(/\d+(?:\.\d+)?/g, '#'); if (!twoTemplate.has(t)) twoTemplate.set(t, []); twoTemplate.get(t).push([m.id, l]); }
const pair = [...twoTemplate.entries()].sort((a, b) => b[1].length - a[1].length)[0];
const pairIds = [...new Set(pair[1].map(x => x[0]))].slice(0, 2);
const nums = pairIds.map(id => linesOf(id).find(l => l.replace(/\d+(?:\.\d+)?/g, '#') === pair[0]).match(/\d+(?:\.\d+)?/g).map(Number));
const want2 = nums[0].map((n, i) => nums.reduce((t, ns) => t + ns[i], 0));
const s2 = T.summary(model, { classIndex: witch.index, ascId: null, alloc: new Set(pairIds) });
const row2 = s2.totals.find(r => r.template === pair[0]);
check('a two-number line ("Adds 3 to 5 ...") sums each number', !!row2 && JSON.stringify(row2.text.match(/\d+(?:\.\d+)?/g).map(Number)) === JSON.stringify(want2),
    `${pairIds.length} nodes: ${nums.map(n => n.join('-')).join(' + ')} -> "${row2 && row2.text}"`);
const noNumber = [...model.nodes.values()].find(m => !m.asc && m.kind === 'notable' && linesOf(m.id).some(l => !/\d/.test(l)));
const sU = T.summary(model, { classIndex: witch.index, ascId: null, alloc: new Set([noNumber.id]) });
const noNumLine = linesOf(noNumber.id).find(l => !/\d/.test(l));
check('a line with no number lands in Unique effects', sU.unique.some(u => u.text === noNumLine.trim() && u.from === noNumber.raw.name) && !sU.totals.some(r => r.text === noNumLine),
    `${noNumber.raw.name}: "${noNumLine}"`);
const ks = [...model.nodes.values()].find(m => m.kind === 'keystone' && linesOf(m.id).some(l => /\d/.test(l)));
const sK = T.summary(model, { classIndex: witch.index, ascId: null, alloc: new Set([ks.id]) });
check('every keystone line lands in Unique effects, numbers or not', sK.totals.length === 0 && sK.unique.length === linesOf(ks.id).length, `${ks.raw.name}: ${sK.unique.length} lines`);
const real = T.restore(model, witch.index, infernalist.id, added);
T.allocate(model, real, '10694');
const sR = T.summary(model, real);
check('a real build\'s summary counts its ascendancy nodes too', sR.nodes === [...real.alloc].filter(id => !['classStart', 'ascStart'].includes(model.nodes.get(id).kind) && linesOf(id).length).length && [...real.alloc].some(id => model.nodes.get(id).asc),
    `${sR.nodes} nodes, ${sR.totals.length} totals, ${sR.unique.length} unique`);

// 14b. A line's singular and plural are one total: Pathfinder's two "Grants 1 Passive Skill Point" and "Grants 4 Passive Skill Points".
const pf1 = [...model.nodes.values()].filter(m => m.asc === pathfinder.id && T.grantedBy(model, gr, m.id) === 1).map(m => m.id);
const pf4 = sorcKey ? sorc.id : [...model.nodes.values()].find(m => m.asc === pathfinder.id && T.grantedBy(model, gr, m.id) === 4).id; // 1.0: Path Seeker picked as the Sorceress
const sP = T.summary(model, { classIndex: ranger.index, ascId: pathfinder.id, alloc: new Set([...pf1, pf4]), choice: new Map(sorcKey ? [[pf4, sorcKey]] : []) });
const sP2 = T.summary(model, { classIndex: ranger.index, ascId: pathfinder.id, alloc: new Set(pf1) });
check('"Grants 1 Passive Skill Point" x2 + "Grants 4 Passive Skill Points" read as one total', sP.totals.filter(t => /Passive Skill Point/.test(t.text)).length === 1
    && sP.totals.some(t => t.text === `Grants ${pf1.length + 4} Passive Skill Points` && t.nodes === pf1.length + 1)
    && sP2.totals.some(t => t.text === `Grants ${pf1.length} Passive Skill Point${pf1.length === 1 ? '' : 's'}` && t.nodes === pf1.length),
    sP.totals.filter(t => /Passive Skill Point/.test(t.text)).map(t => `"${t.text}" (${t.nodes})`).join(', ') + ' / ' + sP2.totals.filter(t => /Passive Skill Point/.test(t.text)).map(t => `"${t.text}" (${t.nodes})`).join(', '));
const multi = [...model.nodes.values()].find(m => !m.asc && m.kind !== 'keystone' && linesOf(m.id).some(l => l.includes('\n') && /\d/.test(l)));
if (multi) {
    const sM = T.summary(model, { classIndex: witch.index, ascId: null, alloc: new Set([multi.id]) });
    const parts = linesOf(multi.id).flatMap(l => l.split('\n')).filter(x => x.trim());
    check('a stat holding two lines is summed line by line', sM.totals.length + sM.unique.length === parts.length, `${multi.raw.name}: ${parts.length} lines`);
}

// 14c. The summary sorted by kind (T120): headlines, guaranteed / conditional, the grand totals, his "Attack & Skill Speed" and Movement Speed.
{
    const H = (t) => { const k = T.headsOf(t); return k ? k.keys.join('+') + (k.reduced ? ' reduced' : '') + (k.conditional ? ' C' : ' G') : 'none'; };
    const cases = [
        ['#% increased Attack Damage', 'attack+allDamage G'], ['#% increased Attack Damage while moving', 'attack+allDamage C'],
        ['#% increased Physical Damage', 'physical+allDamage G'], ['#% increased Chaos Damage', 'chaos+allDamage G'], ['#% increased Spell Damage', 'spell+allDamage G'],
        ['#% increased Skill Speed', 'attackSkillSpeed G'], ['#% reduced Attack Speed', 'attackSkillSpeed reduced G'], ['#% increased Melee Attack Speed', 'attackSkillSpeed G'],
        ['#% increased Attack and Cast Speed with Lightning Skills', 'attackSkillSpeed+castSpeed C'], ['#% increased Cast Speed', 'castSpeed G'],
        ['#% increased Movement Speed', 'movementSpeed G'], ['#% increased Movement Speed if you\'ve Killed Recently', 'movementSpeed C'],
        ['#% reduced Movement Speed Penalty from using Skills while moving', 'none'], ['#% increased Projectile Speed', 'none'],
        ['#% increased Critical Hit Chance', 'critChance G'], ['#% increased Critical Damage Bonus for Attack Damage', 'critDamage G'],
        ['#% increased Critical Damage Bonus with Quarterstaves', 'critDamage C'], ['#% increased Elemental Damage with Attacks', 'elemental+allDamage G'],
        ['#% increased Damage with Daggers', 'damage+allDamage C'], ['#% increased Totem Damage', 'otherDamage+allDamage G'],
        ['#% increased Armour and Evasion Rating', 'armour+evasion G'], ['#% increased Armour, Evasion and Energy Shield', 'armour+evasion+energyShield G'],
        ['#% increased Global Defences', 'armour+evasion+energyShield G'], ['#% increased maximum Life, Mana and Energy Shield', 'energyShield G'],
        ['#% increased Armour while stationary', 'armour C'], ['#% increased maximum Life', 'none'], ['Adds # to # Fire Damage', 'none'], ['+# to Strength', 'none'],
    ];
    const wrong = cases.filter(([t, want]) => H(t) !== want);
    check('each line goes to its headlines, guaranteed or conditional (' + cases.length + ' lines)', wrong.length === 0, wrong.map(([t, w]) => `"${t}" -> ${H(t)}, want ${w}`).join('; '));
    const tp = T.templateOf('10% increased Damage if you\'ve consumed a Frenzy Charge in the past 8 seconds');
    check('a condition\'s number stays in the words ("in the past 8 seconds")', tp.template === '#% increased Damage if you\'ve consumed a Frenzy Charge in the past 8 seconds' && tp.numbers.join() === '10', JSON.stringify(tp));

    const made = { totals: [
        { template: '#% increased Attack Damage', text: '30% increased Attack Damage', nodes: 2, values: [30], ids: ['a', 'b'] },
        { template: '#% increased Attack Damage while moving', text: '20% increased Attack Damage while moving', nodes: 1, values: [20], ids: ['c'] },
        { template: '#% increased Fire Damage', text: '15% increased Fire Damage', nodes: 1, values: [15], ids: ['d'] },
        { template: '#% reduced Attack Speed', text: '5% reduced Attack Speed', nodes: 1, values: [5], ids: ['e'] },
        { template: '#% increased Skill Speed', text: '8% increased Skill Speed', nodes: 1, values: [8], ids: ['f'] },
        { template: '+# to Strength', text: '+10 to Strength', nodes: 1, values: [10], ids: ['g'] },
    ], unique: [], nodes: 7 };
    const k = T.kinds(made);
    const head = (key) => k.sections.flatMap(s => s.heads).find(h => h.key === key);
    const atk = head('attack'), all = head('allDamage'), spd = head('attackSkillSpeed');
    check('a headline adds its lines and splits them guaranteed / conditional', atk && atk.value === 50 && atk.guaranteed === 30 && atk.conditional === 20
        && atk.guaranteedIds.join() === 'a,b' && atk.conditionalIds.join() === 'c' && atk.lines[0].conditional === false, atk ? `${atk.value} (${atk.guaranteed} / ${atk.conditional})` : 'no head');
    check('"Damage (all kinds)" holds every damage line as one number', all && all.value === 65 && all.guaranteed === 45 && all.conditional === 20, all ? `${all.value}` : 'no head');
    check('Attack & Skill Speed is attack speed and skill speed together, reduced counting against', spd && spd.label === 'Attack & Skill Speed' && spd.value === 3, spd ? `${spd.label} ${spd.value}` : 'no head');
    check('a line no headline takes goes to Other lines; sections keep their order', k.other.length === 1 && k.other[0].text === '+10 to Strength'
        && k.sections.map(s => s.name).join() === 'Grand totals,Damage,Speed', `other ${k.other.length}, sections ${k.sections.map(s => s.name).join(', ')}`);

    // Every node of the tree (bar the ascendancies) taken at once: nothing lost, every head adds up, the grand total is the damage heads together.
    const everything = new Set([...model.nodes.values()].filter(m => !m.asc && m.kind !== 'classStart' && m.kind !== 'ascStart').map(m => m.id));
    const t0 = Date.now();
    const sAll = T.summary(model, { classIndex: witch.index, ascId: null, alloc: everything });
    const kAll = T.kinds(sAll);
    const ms = Date.now() - t0;
    const heads = kAll.sections.flatMap(s => s.heads);
    const taken = new Set(heads.flatMap(h => h.lines.map(l => l.text)));
    const lost = sAll.totals.filter(t => !taken.has(t.text) && !kAll.other.includes(t));
    const badSplit = heads.filter(h => Math.abs(h.guaranteed + h.conditional - h.value) > 0.01 || Math.abs(h.lines.reduce((x, l) => x + l.value, 0) - h.value) > 0.01);
    const typeSum = heads.filter(h => h.section === 'Damage').reduce((x, h) => x + h.value, 0);
    const allD = heads.find(h => h.key === 'allDamage');
    check('every total is in a headline or in Other lines', lost.length === 0, `${sAll.totals.length} totals, ${kAll.other.length} other, lost ${lost.slice(0, 3).map(t => t.text).join('; ')}`);
    check('every headline: guaranteed + conditional = its value = its lines added', badSplit.length === 0, `${heads.length} heads; off: ${badSplit.map(h => h.key).join(', ')}`);
    check('"Damage (all kinds)" = the Damage section\'s headlines added', allD && Math.abs(allD.value - typeSum) < 0.01, `${allD && allD.value} vs ${Math.round(typeSum * 100) / 100}`);
    check('his headlines are all there on the whole tree (Attack Damage, Spell Damage, Attack & Skill Speed, Cast Speed, Movement Speed, both crits, Armour)',
        ['attack', 'spell', 'attackSkillSpeed', 'castSpeed', 'movementSpeed', 'critChance', 'critDamage', 'armour', 'allDamage'].every(key => heads.some(h => h.key === key)),
        heads.map(h => `${h.label} ${h.value}`).join(', '));
    check('no condition\'s number is ever added ("# seconds", "per #", "past #")', !sAll.totals.some(t => /# (?:seconds?|metres?)\b|\b(?:per|past) #/.test(t.template)),
        sAll.totals.filter(t => /# (?:seconds?|metres?)\b|\b(?:per|past) #/.test(t.template)).slice(0, 3).map(t => t.template).join('; '));
    check('every headline\'s nodes are allocated nodes', heads.every(h => h.ids.every(id => everything.has(id))), `${heads.reduce((x, h) => x + h.ids.length, 0)} ids`);
    check('the whole tree is summed and sorted fast (< 250 ms)', ms < 250, `${ms} ms, ${everything.size} nodes`);
}


// 15. Weapon sets (T108, PoB's allocMode): a set's path and nodes, the other set kept apart, a main click through a set making it main, removal.
{
    const ws = T.fresh(model, witch.index, null);
    const f0 = T.paths(model, ws, 0);
    const notables = [...model.nodes.values()].filter(m => m.kind === 'notable' && !m.asc && f0.dist.has(m.id)).sort((a, b) => f0.dist.get(a.id) - f0.dist.get(b.id));
    const n1 = notables[0].id;
    const p1 = T.allocate(model, ws, n1, null, 1);
    const c1 = T.counts(model, ws);
    check('a weapon set 1 click takes the path as set 1 nodes', p1.length > 0 && p1.every(id => T.modeOf(ws, id) === 1) && c1.ws1 === p1.length && c1.main === 0 && c1.ws2 === 0,
        `${model.nodes.get(n1).raw.name}: ${p1.length} nodes, counts main ${c1.main} / set 1 ${c1.ws1} / set 2 ${c1.ws2}`);
    const f2 = T.paths(model, ws, 2);
    const through = [...f2.prev.entries()].filter(([, from]) => T.modeOf(ws, from) === 1).length;
    check('weapon set 2 never paths from or through set 1 nodes', through === 0, `${through} steps from a set 1 node`);
    const f1 = T.paths(model, ws, 1);
    const via1 = [...f1.prev.entries()].filter(([, from]) => T.modeOf(ws, from) === 1).length;
    check('weapon set 1 paths on from its own nodes', via1 > 0, `${via1} steps from set 1 nodes`);
    // The second notable for set 2: its path never reuses set 1's nodes.
    const n2 = notables.find(m => m.id !== n1 && !ws.alloc.has(m.id) && T.pathTo(model, ws, m.id, f2));
    const p2 = T.allocate(model, ws, n2.id, f2, 2);
    const c2 = T.counts(model, ws);
    check('a weapon set 2 click takes its own path as set 2 nodes', p2.length > 0 && p2.every(id => T.modeOf(ws, id) === 2) && c2.ws2 === p2.length && c2.ws1 === p1.length,
        `${n2.raw.name}: ${p2.length} nodes; counts set 1 ${c2.ws1}, set 2 ${c2.ws2}, main ${c2.main}`);
    // The kept entries carry the sets, and a restore gives the same build back.
    const kept = T.entries(model, ws);
    const back2 = T.restore(model, witch.index, null, kept);
    check('a build with weapon sets is kept and restored whole', back2.alloc.size === ws.alloc.size && [...ws.alloc].every(id => T.modeOf(back2, id) === T.modeOf(ws, id)),
        `${kept.filter(e => typeof e === 'object').length} weapon-set entries of ${kept.length}`);
    // A keystone is never a weapon-set node (PoB); a main click on one next to set nodes is refused too.
    const key = [...model.nodes.values()].filter(m => m.kind === 'keystone' && !m.asc && f0.dist.has(m.id)).sort((a, b) => f0.dist.get(a.id) - f0.dist.get(b.id))[0];
    const before = ws.alloc.size;
    const taken = T.allocate(model, ws, key.id, null, 1);
    check('a weapon-set click on a keystone takes nothing', taken.length === 0 && ws.alloc.size === before && !!T.blockedReason(model, ws, key.id, 1), T.blockedReason(model, ws, key.id, 1));
    // A main-tree node hanging only on set 1 nodes is not connected (a main node connects through the main tree only); as a set 1 node it is.
    const beyond = model.nodes.get(n1).links.find(o => !ws.alloc.has(o) && T.canStep(model, ws, model.nodes.get(n1), model.nodes.get(o), true) && !model.nodes.get(o).links.some(x => ws.alloc.has(x) && x !== n1));
    if (beyond) {
        const asMain = T.fromSnapshot(T.snapshot(ws)); asMain.alloc.add(beyond);
        const asSet = T.fromSnapshot(T.snapshot(ws)); asSet.alloc.add(beyond); asSet.mode.set(beyond, 1);
        check('a main node hanging on set 1 nodes only is not connected; a set 1 node there is', !T.connected(model, asMain).has(beyond) && T.connected(model, asSet).has(beyond),
            `${model.nodes.get(beyond).raw.name || beyond}`);
        // A main click one step past the set 1 notable: the set 1 branch out to it becomes main (PoB's promotion), nothing of set 2 changes.
        const promo = T.fromSnapshot(T.snapshot(ws));
        const pp = T.allocate(model, promo, beyond, null, 0);
        const cp = T.counts(model, promo);
        check('a main click through a set 1 branch makes the branch main again', pp.length === 1 && T.modeOf(promo, n1) === 0 && p1.every(id => T.modeOf(promo, id) === 0) && cp.ws1 === 0 && cp.ws2 === p2.length,
            `counts main ${cp.main}, set 1 ${cp.ws1}, set 2 ${cp.ws2}`);
    }
    // Removing a set 1 node (the same click again) takes it and what hangs on it; set 2 stays.
    const gone = T.deallocate(model, ws, p1[p1.length - 1]);
    const c3 = T.counts(model, ws);
    check('removing the first set 1 node takes the whole set 1 branch, set 2 stays', gone.length === p1.length && c3.ws1 === 0 && c3.ws2 === p2.length, `${gone.length} removed`);
}

// 16. Undo and redo (T105): snapshots in, the same builds back out in order; a new change empties redo; the list is capped.
{
    const h = T.history(3);
    let s = T.fresh(model, witch.index, null);
    const f = T.paths(model, s, 0);
    const picks = [...model.nodes.values()].filter(m => m.kind === 'notable' && !m.asc && f.dist.has(m.id)).sort((a, b) => f.dist.get(a.id) - f.dist.get(b.id)).slice(0, 2);
    const sizes = [s.alloc.size];
    T.record(h, T.snapshot(s)); T.allocate(model, s, picks[0].id, null, 0); sizes.push(s.alloc.size);
    T.record(h, T.snapshot(s)); T.allocate(model, s, picks[1].id, null, 1); sizes.push(s.alloc.size);
    const u1 = T.fromSnapshot(T.undo(h, T.snapshot(s)));
    const u2 = T.fromSnapshot(T.undo(h, T.snapshot(u1)));
    const u3 = T.undo(h, T.snapshot(u2));
    const r1 = T.fromSnapshot(T.redo(h, T.snapshot(u2)));
    const r2 = T.fromSnapshot(T.redo(h, T.snapshot(r1)));
    check('undo walks back and redo forward through the same builds', u1.alloc.size === sizes[1] && u2.alloc.size === sizes[0] && u3 === null && r1.alloc.size === sizes[1]
        && r2.alloc.size === sizes[2] && [...r2.alloc].some(id => T.modeOf(r2, id) === 1), `sizes ${sizes.join(' -> ')}; undo ${u1.alloc.size}, ${u2.alloc.size}; redo ${r1.alloc.size}, ${r2.alloc.size}`);
    T.undo(h, T.snapshot(r2));
    T.record(h, T.snapshot(r1));
    check('a new change after an undo empties redo', T.redo(h, T.snapshot(r1)) === null);
    for (let i = 0; i < 5; i++) T.record(h, T.snapshot(s));
    check('the undo list keeps its limit', h.past.length === 3, `${h.past.length} kept of limit 3`);
}

// 17. Sanguimancy (T110): free by GGG's data (isFree), so the Blood Mage's count does not move when it is taken.
{
    const bloodMage = witch.ascendancies.find(a => a.name === 'Blood Mage');
    const sang = [...model.nodes.values()].find(m => m.asc === bloodMage.id && m.raw.name === 'Sanguimancy');
    const bm = T.fresh(model, witch.index, bloodMage.id);
    const path = T.allocate(model, bm, sang.id, null, 0);
    const c = T.counts(model, bm);
    const paid = path.filter(id => !model.nodes.get(id).raw.isFree && !model.nodes.get(id).raw.isMultipleChoiceOption).length;
    check('Sanguimancy costs no ascendancy point', !!sang && sang.raw.isFree === true && path.includes(sang.id) && c.asc === paid && c.asc === path.length - 1,
        `node ${sang.id} isFree ${sang.raw.isFree}; its path ${path.length} nodes, ascendancy count ${c.asc}`);
    const free = [...model.nodes.values()].filter(m => m.raw.isFree).map(m => `${m.raw.name} (${m.asc})`);
    check('the free nodes are read from the data, not named', free.length >= 1, free.join(', '));
}

// 18. .build files (T106): GGG's string ids, the class from "ascendancy", weapon sets, a file made here read back the same; his example (a copy in the
// check folder, given as the second argument) loaded and saved again unchanged. The file's author is compared, never printed.
{
    const hunt = model.classes.find(c => c.name === 'Huntress');
    const sw = hunt && hunt.ascendancies.find(a => a.id === 'Huntress2');
    check('a .build ascendancy names its class', JSON.stringify(T.classOf(model, 'Huntress2')) === JSON.stringify({ classIndex: hunt.index, ascId: 'Huntress2' })
        && T.classOf(model, 'Blood Mage').ascId === 'Witch2' && T.classOf(model, 'witch').ascId === null && T.classOf(model, 'Nobody') === null);
    const s = T.fresh(model, hunt.index, sw.id);
    const f = T.paths(model, s, 0);
    const picks = [...model.nodes.values()].filter(m => m.kind === 'notable' && !m.asc && f.dist.has(m.id)).sort((a, b) => f.dist.get(a.id) - f.dist.get(b.id));
    T.allocate(model, s, picks[0].id, null, 0);
    T.allocate(model, s, picks[1].id, null, 1);
    T.allocate(model, s, picks[2].id, null, 2);
    const made = T.toBuild(model, s, null, 'Check build');
    const keys = Object.keys(made.file).join(','); // T115: GGG's layout - the Build object is the file
    const read = T.fromBuild(model, JSON.parse(JSON.stringify(made.file)));
    const again = T.restore(model, read.classIndex, read.ascId, read.entries);
    check('a new .build is GGG\'s layout: name at the top, no "Build" wrapper, no empty author or skills, string ids', keys === 'name,ascendancy,passives'
        && made.file.name === 'Check build' && made.file.ascendancy === 'Huntress2'
        && made.file.passives.every(p => typeof p === 'string' ? !/^\d+$/.test(p) : typeof p.id === 'string' && (p.weapon_set === 1 || p.weapon_set === 2)),
        `${keys}; ${made.file.passives.length} passives, ${made.file.passives.filter(p => typeof p === 'object').length} on weapon sets, ${made.skipped.length} without a string id`);
    check('a .build made here reads back to the same build', read.missing.length === 0 && again.alloc.size === s.alloc.size && [...s.alloc].every(id => again.alloc.has(id) && T.modeOf(again, id) === T.modeOf(s, id)));
    const odd = T.fromBuild(model, { Build: { ascendancy: 'Huntress2', passives: ['not_a_node_1', { id: 'nor_this', weapon_set: 1 }] } });
    check('ids this tree does not have are listed', odd.missing.length === 2 && odd.entries.length === 0, odd.missing.join(', '));
    check('a file with neither GGG\'s fields nor a "Build" is refused', !!T.fromBuild(model, { foo: 1 }).error && !!T.fromBuild(model, [1]).error);
    const top = T.fromBuild(model, { name: 'Top', ascendancy: 'Huntress2', passives: [] });
    check('a file in GGG\'s layout (fields at the top) is read', !top.error && top.name === 'Top' && top.ascId === 'Huntress2');
    const emptied = T.toBuild(model, s, { Build: { name: 'Old', author: '', ascendancy: 'Huntress2', passives: [], skills: [] } }, 'Old').file;
    check('a file loaded in the "Build" layout is saved without it, an empty author left out, its skills kept',
        !('Build' in emptied) && !('author' in emptied) && emptied.name === 'Old' && Array.isArray(emptied.skills), Object.keys(emptied).join(','));

    const example = process.argv[3];
    if (example) {
        const raw = fs.readFileSync(example, 'utf8').replace(/^﻿/, '');
        const obj = JSON.parse(raw);
        const got = T.fromBuild(model, obj);
        const st = T.restore(model, got.classIndex, got.ascId, got.entries);
        const kept = got.entries.length, connectedCount = [...st.alloc].filter(id => { const k = model.nodes.get(id).kind; return k !== 'classStart' && k !== 'ascStart'; }).length;
        const wsIn = (obj.Build || obj).passives.filter(p => typeof p === 'object');
        const wsBack = [...st.alloc].filter(id => T.modeOf(st, id) > 0).length;
        check('his example .build loads: class, ascendancy, every id found and connected, every weapon set kept', got.classIndex === hunt.index && got.ascId === (obj.Build || obj).ascendancy
            && got.missing.length === 0 && connectedCount === kept && wsBack === wsIn.length,
            `${(obj.Build || obj).ascendancy}: ${(obj.Build || obj).passives.length} passives, ${got.missing.length} missing, ${connectedCount} connected, ${wsBack} of ${wsIn.length} weapon-set entries, ${got.skills.length} skills`);
        const inner = obj.Build || obj;
        const saved = T.toBuild(model, st, obj, inner.name).file;
        const same = (a, b) => JSON.stringify(a) === JSON.stringify(b);
        check('saved again, it is the same Build object in GGG\'s layout: keys, ascendancy, passives in order, weapon sets, skills, name, author',
            !('Build' in saved) && same(Object.keys(saved), Object.keys(inner)) && saved.ascendancy === inner.ascendancy
            && same(saved.passives, inner.passives) && same(saved.skills, inner.skills) && saved.name === inner.name
            && saved.author === inner.author && same(saved, inner),
            `Build object equal: ${same(saved, inner)}; author equal: ${saved.author === inner.author} (not printed)`);
    } else console.log('SKIP  his example .build (no second argument)');
}

// 10b. T116: what changed from an older tree - the same tree against itself, then a made-up newer copy (one notable's lines changed, one renamed,
// one small node moved, one repeated-name small node given lines new for that name).
{
    const self = T.changes(model, data);
    check('the same tree against itself: nothing New or Changed', self.size === 0, `${self.size} marked`);
    const newer = JSON.parse(JSON.stringify(data));
    const ids = Object.keys(newer.nodes).filter(k => k !== 'root' && typeof newer.nodes[k].x === 'number');
    const named = (pred) => ids.find(k => { const n = newer.nodes[k]; return n.name && !n.classStartIndex && !n.isAscendancyStart && !n.isMastery && pred(n); });
    const count = new Map();
    for (const k of ids) { const n = newer.nodes[k]; if (n.name) count.set(n.name, (count.get(n.name) || 0) + 1); }
    const notable = named(n => n.isNotable && !n.ascendancyId && count.get(n.name) === 1 && (n.stats || []).length > 0);
    const renamed = named(n => n.isNotable && !n.ascendancyId && count.get(n.name) === 1 && n.name !== newer.nodes[notable].name);
    const moved = named(n => !n.isNotable && !n.isKeystone && count.get(n.name) > 3 && (n.stats || []).length > 0);
    const repeated = ids.find(k => k !== moved && newer.nodes[k].name === newer.nodes[moved].name);
    const before = newer.nodes[notable].stats.slice();
    newer.nodes[notable].stats = ['12% increased Made-up Damage'];
    newer.nodes[renamed].name = 'A Made-up Notable';
    newer.nodes[moved].x += 500; newer.nodes[moved].y -= 300;
    newer.nodes[repeated].stats = ['+99 to Made-up Strength'];
    const ch = T.changes(T.build(newer), data);
    const kinds = [...ch].map(([id, c]) => `${newer.nodes[id].name}: ${c.kind}`).join('; ');
    check('a made-up newer tree: exactly the changed notable, the renamed one (New) and the repeated-name node with new lines are marked',
        ch.size === 3 && ch.get(notable).kind === 'changed' && ch.get(renamed).kind === 'new' && ch.get(repeated).kind === 'changed' && !ch.has(moved), kinds);
    check('the changed notable keeps its 0.5 lines for the hover box; the repeated name (several lines before) has none',
        JSON.stringify(ch.get(notable).before) === JSON.stringify(before.map(T.cleanText)) && ch.get(repeated).before === null);
    check('a build is kept per game version: 0.5 trees keep the bare key, 1.0 trees "1.0 "',
        T.buildKey('0.5.2', 'Witch', 'Witch1') === 'Witch|Witch1' && T.buildKey('0.5.0', 'Witch', null) === 'Witch|' && T.buildKey('1.0.0', 'Witch', 'Witch1') === '1.0 Witch|Witch1'
        && T.buildKey('v1.0.1', 'Witch', '') === '1.0 Witch|', [T.buildKey('0.5.2', 'Witch', 'Witch1'), T.buildKey('1.0.0', 'Witch', 'Witch1'), T.buildKey('v1.0.1', 'Witch', '')].join(' / '));
    const t1 = process.hrtime.bigint();
    T.changes(model, data);
    const cms = Number(process.hrtime.bigint() - t1) / 1e6;
    check('the comparison takes well under a second (it runs once per tree pair)', cms < 500, `${cms.toFixed(1)} ms`);
}

// 10c. Round 59 (Dillon 12-16 21:02 UTC: "It needs to be able to handle a third weapon set."): Manifold Master gives a third set (1.0's Master at Arms).
{
    const J = JSON.stringify;
    const duelist = model.classes.find(c => c.name === 'Duelist');
    const master = [...model.nodes.values()].find(m => m.raw.name === 'Manifold Master');
    check('the tree names what gives a third weapon set (0.5 has nothing)', master ? model.thirdSet.length === 1 && model.thirdSet[0] === master.id : model.thirdSet.length === 0, J(model.thirdSet));
    const nearestTo = (st, ws, kind) => {
        const f = T.paths(model, st, ws);
        let best = null;
        for (const [id, m] of model.nodes) {
            if (m.kind !== (kind || 'notable') || m.asc || st.alloc.has(id)) continue;
            const p = T.pathTo(model, st, id, f);
            if (p && (!best || p.length < best.path.length)) best = { id, path: p };
        }
        return best;
    };
    const take = (st, id, ws) => { const n = st.alloc.size; T.allocate(model, st, id, T.paths(model, st, ws), ws); return st.alloc.size - n; };
    if (duelist && master) {
        const st = T.fresh(model, duelist.index, master.asc);
        for (let i = 0; i < 3; i++) take(st, nearestTo(st, 0).id, 0);
        check('two weapon sets before Manifold Master', T.setCount(model, st) === 2);
        const far = nearestTo(st, 1).id;
        const took = take(st, far, 3);
        check('a point on set 3 before it takes nothing, and the page has the reason in words', took === 0 && /Manifold Master/.test(T.blockedReason(model, st, far, 3, T.paths(model, st, 3)) || ''),
            T.blockedReason(model, st, far, 3, T.paths(model, st, 3)));
        take(st, master.id, 0);
        check('three sets with it', T.setCount(model, st) === 3 && st.alloc.has(master.id));
        // the same notable on all three sets one after another: each set's path leaves from the main tree
        const paths = [];
        for (const ws of [1, 2, 3]) { const n = nearestTo(st, ws); paths.push(n.path.length); take(st, n.id, ws); }
        const c = T.counts(model, st);
        check('a path on each of the three sets, counted apart', c.ws1 === paths[0] && c.ws2 === paths[1] && c.ws3 === paths[2] && c.sets === 3, J(c) + ' paths ' + J(paths));
        const without = T.budget({ toSets: 0, ws1: 24, ws2: 20, ws3: 0 }, 115, 24), with6 = T.budget({ toSets: 6, ws1: 24, ws2: 20, ws3: 24 }, 115, 24), past = T.budget({ toSets: 6, ws1: 24, ws2: 20, ws3: 28 }, 115, 24);
        check('24 set points read "of 24" without Manifold Master and "of 30" with it; the main tree gives up a point for each one past 24', c.toSets === 6
            && J(without) === J({ perSet: 24, main: 115, used: 0 }) && J(with6) === J({ perSet: 30, main: 115, used: 0 }) && J(past) === J({ perSet: 30, main: 111, used: 4 }), J([without, with6, past]));
        // a set's list of where its points are: every point of the set once, and the place it leaves the main tree
        const ids3 = [...st.alloc].filter(id => T.modeOf(st, id) === 3).sort();
        const branches = T.setBranches(model, st, 3);
        check('where set 3\'s points are: each of them once, from a main-tree passive', J(branches.flatMap(x => x.ids).sort()) === J(ids3) && branches.reduce((n, x) => n + x.points, 0) === c.ws3
            && branches.every(x => x.from && T.modeOf(st, x.from.id) === 0), J(branches.map(x => [x.points, x.from && x.from.name, x.notables.map(n => n.name)])));
        // Weapon Mastery: one per weapon set
        const masteries = [...model.nodes.values()].filter(m => m.setMastery);
        take(st, masteries[0].id, 3);
        take(st, masteries[1].id, 1);
        check('a Weapon Mastery per set: set 3 has its own, set 1 another', T.masteryOf(model, st, 3) === masteries[0].id && T.masteryOf(model, st, 1) === masteries[1].id && !T.masteryOf(model, st, 2), masteries.length + ' masteries');
        // saved to a .build and read again
        const file = T.toBuild(model, st, null, 'Three sets').file;
        const on = (k) => file.passives.filter(p => typeof p === 'object' && p.weapon_set === k).length;
        const back = T.fromBuild(model, JSON.parse(J(file)));
        const again = T.restore(model, back.classIndex, back.ascId, back.entries);
        const same = [...st.alloc].sort().join() === [...again.alloc].sort().join() && [...st.alloc].every(id => T.modeOf(st, id) === T.modeOf(again, id));
        check('the .build has weapon_set 3 and reads back the same: every passive, every set', on(3) > 0 && back.missing.length === 0 && same, on(1) + ' / ' + on(2) + ' / ' + on(3) + ' on sets 1 / 2 / 3');
        // taking Manifold Master off: set 3's points go with it, the other sets stay
        const off = T.restore(model, back.classIndex, back.ascId, back.entries);
        T.deallocate(model, off, master.id);
        const left = T.counts(model, off);
        check('Manifold Master taken off: no point stays on a set that is not there', left.ws3 === 0 && left.sets === 2 && left.ws1 === c.ws1 && left.ws2 === c.ws2 && ![...off.alloc].some(id => T.modeOf(off, id) === 3), J(left));
        // a Path of Building tree mapped: the same passives, its sets, picks and notes
        const real = [...st.alloc].filter(id => !['classStart', 'ascStart'].includes(model.nodes.get(id).kind));
        const own = (k) => real.filter(id => T.modeOf(st, id) === k && !model.nodes.get(id).setMastery).map(Number);
        const pob = { nodes: real.map(Number).concat([99999991]), sets: { 1: own(1), 2: own(2), 3: own(3) }, ascId: master.asc, notes: { [real[0]]: 'first' }, str: [], dex: [], int: [], picks: {} };
        const map = T.fromPob(model, pob);
        const got = T.restore(model, map.classIndex, map.ascId, map.entries);
        check('a Path of Building tree becomes the same build: passives, sets, the note, one unknown number counted', map.classIndex === duelist.index && map.ascId === master.asc && map.missing.length === 1
            && [...got.alloc].sort().join() === [...st.alloc].sort().join() && own(3).every(id => T.modeOf(got, String(id)) === 3) && map.passives.some(p => p.additional_text === 'first'), J(map.counts));
        check('the two masteries of a Path of Building tree, which names no set for them, go to different sets', new Set(masteries.slice(0, 2).map(m => T.modeOf(got, m.id))).size === 2
            && map.guessed.length === 2, J(map.guessed));
        // the file of an import: GGG's fields only, the ascendancy line only when there is one, nothing empty
        const whole = T.importFile('Mine', master.asc, map.passives, [{ id: 'x' }], [{ inventory_id: 'Weapon3', slot_x: 0, slot_y: 0 }]), bare = T.importFile('Mine', null, map.passives, [], []);
        check('the file of an import has GGG\'s fields in GGG\'s order, and none that is empty', J(Object.keys(whole)) === J(['name', 'ascendancy', 'passives', 'skills', 'inventory_slots']) && J(Object.keys(bare)) === J(['name', 'passives']));
        // what a loaded file says about a passive (its level, its note) is kept when it is saved again
        const noted = JSON.parse(J(file)), p0 = noted.passives.findIndex(p => typeof p === 'object' && p.weapon_set === 3);
        noted.passives[p0] = { ...noted.passives[p0], level_interval: [10, 20], additional_text: 'his note' };
        const readNoted = T.fromBuild(model, noted), stNoted = T.restore(model, readNoted.classIndex, readNoted.ascId, readNoted.entries);
        const savedNoted = T.toBuild(model, stNoted, noted, 'Three sets').file.passives.find(p => p.id === noted.passives[p0].id);
        check('a passive\'s level and note in a loaded .build are kept when it is saved', savedNoted && savedNoted.additional_text === 'his note' && J(savedNoted.level_interval) === '[10,20]' && savedNoted.weapon_set === 3, J(Object.keys(savedNoted || {})));
    }
    // no ascendancy picked: no line for it (the game refuses the class's name there, T126), and the class is found again by its passives
    const plain = T.fresh(model, witch.index, null);
    take(plain, nearestTo(plain, 0).id, 0);
    const none = T.toBuild(model, plain, null, 'No ascendancy').file, readNone = T.fromBuild(model, none, witch.index);
    check('no ascendancy picked: the .build has no "ascendancy" line, and reading it finds the class again', !('ascendancy' in none) && readNone.classIndex === witch.index && !readNone.ascId, J(Object.keys(none)));
    const old = T.fresh(model, witch.index, null);
    for (const ws of [1, 2]) take(old, nearestTo(old, ws).id, ws);
    check('a class without it keeps two weapon sets', T.setCount(model, old) === 2 && T.counts(model, old).sets === 2 && take(old, nearestTo(old, 1).id, 3) === 0);
}

// 11. Speed: the search from everything allocated, timed (it runs on every hover).
const t0 = process.hrtime.bigint();
for (let i = 0; i < 50; i++) T.paths(model, back);
const ms = Number(process.hrtime.bigint() - t0) / 1e6 / 50;
check('the path search is fast enough for every hover (< 15 ms)', ms < 15, `${ms.toFixed(2)} ms per search`);

console.log(failed === 0 ? `ALL ${cases} CASES PASS` : `${failed} OF ${cases} CASES FAIL`);
process.exit(failed === 0 ? 0 : 1);
