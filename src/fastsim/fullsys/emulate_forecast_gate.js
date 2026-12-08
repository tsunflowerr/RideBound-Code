// CỔNG KIỂM DỰ BÁO (đóng dấu trước khi chạy RideBound): chạy riêng dự báo vòng kín, không có Shadow.
// Nhánh FS-G2-RCE35-CL = G2 (chuyển khách đang chờ, tối đa 8 xe đích) + luật C với hạn mức kiểu Elmi (RCE35) + dự báo
// CL (hồ sơ prev4 của ngày và khung giờ, clipPickup). Chạy trên hai ô F14 nút đầy đủ d20190919-vf-r0-w08 và
// d20190919-vf-r0-w17, ở chế độ adapter (làm tròn ms từng chặng) bằng engine_wf15_clint.js. Cột khách giống
// emulate_via_full.js; ghi thêm file -counts.tsv và -profiles.json.
// Chạy: node emulate_forecast_gate.js <data root> <out.tsv>   (không ghi đè file có sẵn)
'use strict';
const fs = require('fs');
const path = require('path');
const FS = require('./emulate_fullsys.js');
const ECL = require('../engines/engine_wf15_clint.js');
const FC = require('../wf20/scripts/forecast.js');
const INDEX = JSON.parse(fs.readFileSync(path.join(require('../paths.js').DATA, 'wf7/c-forecast/results/accuracy-index-2019.json'), 'utf8'));
const K8 = { reopt: { g2: 99, g2Targets: 8 }, lock: 'ratchet' };
const ROLE = 'FS-G2-RCE35-CL';

const [root, out] = process.argv.slice(2);
if (!root || !out || fs.existsSync(out)) { console.error('usage / output exists'); process.exit(2); }
const lines = ['role\tcell\trequestId\tlifecycle\tt0\tp0\tD0\tA\tserved\tsumAbsC\tnonzeroC\tnetC\tmaxAbsC\tshared'];
const counts = ['role\tcell\triders\tserved\trejected\trelocations\tdecisions\tclippedInitial\tclippedRevision\tms'];
const profiles = {};
for (const [day, win] of [['2019-09-19', 'w08'], ['2019-09-19', 'w17']]) {
  const cell = `d${day.replace(/-/g, '')}-vf-r0-${win}`;
  const P = FS.prepareViaCell(cell, root);
  const prof = FC.profile(day, win === 'w08' ? 32 : 68, 'prev4', INDEX, 15);
  if (!prof) throw new Error('no forecast sources');
  profiles[cell] = prof;
  const t = Date.now();
  const res = ECL.simulate(P, { ...JSON.parse(JSON.stringify(K8)), arm: { name: 'RCE', alpha: 0.35 }, forecast: { prof, clipPickup: true } });
  const ms = Date.now() - t;
  for (const r of res.riders) {
    lines.push([ROLE, cell, r.rq, '', r.t0, r.p0, '', Number.isFinite(r.A) ? r.A : '', r.served ? 1 : 0, r.S, r.k, r.net, r.M, r.shared ? 1 : 0].join('\t'));
  }
  const d = res.diag || {}, fc = res.fcCount || {};
  counts.push([ROLE, cell, res.riders.length, res.riders.filter(r => r.served).length, res.rejected, d.relocations, d.genDecisions, fc.clippedInitial, fc.clippedRevision, ms].join('\t'));
  console.log(`${ROLE} ${cell}: riders ${res.riders.length}, served ${res.riders.filter(r => r.served).length}, relocations ${d.relocations}, clippedRevision ${fc.clippedRevision}, ${ms} ms`);
}
fs.mkdirSync(path.dirname(out), { recursive: true });
fs.writeFileSync(out, lines.join('\n') + '\n', { flag: 'wx' });
fs.writeFileSync(out.replace(/\.tsv$/, '-counts.tsv'), counts.join('\n') + '\n', { flag: 'wx' });
fs.writeFileSync(out.replace(/\.tsv$/, '-profiles.json'), JSON.stringify(profiles), { flag: 'wx' });
console.log(`wrote ${out}: ${lines.length - 1} rider rows`);
