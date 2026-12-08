// BẢN emulate_sequences.js CHO BẢNG F16 (sinh bằng make_f16_scripts.py, chỉ thay thế có đếm số lần): dùng
// emulate_fullsys_f16.js, các ô và bảng F16.
// GHI CHUỖI GIỜ TRẢ ĐÃ BÁO CỦA TỪNG KHÁCH (để tính visRev60 và TV5, hai chỉ số chính của báo cáo). Hai chỉ số này chỉ
// phụ thuộc chuỗi giờ trả đã báo của từng khách đã phục vụ, mà file dự đoán đã đóng dấu không lưu. Script chạy lại các
// cell-arm bằng emulate_fullsys_f16.js (không sửa, chỉ dùng phần xuất ra): mọi trường đã đóng dấu phải ra bằng nhau
// (kiểm tra tính xác định), rồi ghi cho từng khách chuỗi giờ trả đã báo (p0, rồi p của mỗi lần đổi giờ; bỏ lặp liên
// tiếp), rev60 và tv5.
// Chạy: node emulate_sequences_f16.js <data root> <predictions.tsv đã đóng dấu> <out.tsv>
'use strict';
const fs = require('fs');
const path = require('path');
const FS = require('./emulate_fullsys_f16.js');
const ECL = require('../engines/engine_wf15_clint.js');
const K = path.join(__dirname, '..', 'wf20');
const SH = require(path.join(K, 'scripts/shcore.js'));
const MET = require(path.join(K, 'scripts/metrics_sh.js'));
const CELLS_DIR = path.join(require('../paths.js').DATA, 'wf17/r1-identity-fence-pad/cells/f16/weekdays-P512');
const vfName = c => `d${c.day.replace(/-/g, '')}-vf-r${c.rs}-${c.win}`;

const [root, sealedTsv, out] = process.argv.slice(2);
if (!root || !sealedTsv || !out || fs.existsSync(out)) { console.error('usage / output exists'); process.exit(2); }
const sealed = new Map();
const tsv = fs.readFileSync(sealedTsv, 'utf8').trim().split(/\r?\n/);
const head = tsv[0].split('\t');
for (const line of tsv.slice(1)) {
  const v = line.split('\t'), row = Object.fromEntries(head.map((k, i) => [k, v[i]]));
  sealed.set([row.role, row.cell, row.requestId].join('|'), row);
}
const lines = ['role\tcell\trequestId\tserved\trev60\ttv5\tdropSequence'];
let checked = 0;
for (const c of FS.f16Cells()) {
  const name = vfName(c);
  const rc = SH.readCell(path.join(CELLS_DIR, c.cell + '.json'));
  const P = FS.prepareViaCell(name, root);
  const globalOf = P.meta.nodeIdsFixture.map(id => Number(/^node-(\d{6})$/.exec(id)[1]));
  for (const arm of FS.ARMS) {
    const res = ECL.simulate(P, FS.optionsFor(c, rc, P, globalOf, arm).o);
    let riders = 0;
    for (const r of res.riders) {
      const s = sealed.get([arm.role, name, r.rq].join('|'));
      const now = [r.t0, r.p0, Number.isFinite(r.A) ? r.A : '', r.served ? 1 : 0, r.S, r.k, r.net, r.M, r.shared ? 1 : 0, r.sS, r.aSH, r.bSH].map(String);
      const was = s && [s.t0, s.p0, s.A, s.served, s.sumAbsC, s.nonzeroC, s.netC, s.maxAbsC, s.shared, s.sS, s.aSH, s.bSH];
      if (!was || now.some((x, i) => x !== was[i])) throw new Error(`${arm.role} ${name} ${r.rq}: differs from the sealed rider row`);
      checked++; riders++;
      const seq = [r.p0];
      for (const v of r.revs) if (v[7] !== seq[seq.length - 1]) seq.push(v[7]);
      let shown = r.p0, tv5 = 0;
      for (const v of r.revs) { const p = v[7]; if (Math.abs(p - shown) >= 5000) { tv5 += Math.abs(p - shown); shown = p; } }
      lines.push([arm.role, name, r.rq, r.served ? 1 : 0, MET.hasReversal(r.zs, 60000) ? 1 : 0, tv5, JSON.stringify(seq)].join('\t'));
    }
    const sealedCount = [...sealed.keys()].filter(k => k.startsWith(arm.role + '|' + name + '|')).length;
    if (riders !== sealedCount) throw new Error(`${arm.role} ${name}: ${riders} riders, sealed ${sealedCount}`);
    console.log(`${arm.role} ${name}: ${riders} riders equal to the sealed rows`);
  }
}
fs.writeFileSync(out, lines.join('\n') + '\n', { flag: 'wx' });
console.log(`wrote ${out}: ${lines.length - 1} riders; ${checked} rider rows equal to the sealed predictions`);
