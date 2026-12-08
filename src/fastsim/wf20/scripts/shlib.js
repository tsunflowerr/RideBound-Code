// HÀM DÙNG CHUNG CHO LUỒNG CHÍNH: các cấu hình và bảng prior.
// - CONFIGS: INS = không đổi xe cho khách đang chờ; G2 = bật chuyển khách đang chờ sang xe khác (g2 = 99, tối đa 8 xe
// đích, khóa giờ đón kiểu ratchet).
// - WF: thư mục dữ liệu wf15 (prior, tham số đóng băng, danh sách ngày; chỉ đọc).
// - loadPrior(file, zoneIds): đọc prior_prevhour.csv thành bảng "ngày|khung giờ" -> số chuyến theo vùng đón (O) và vùng
// trả (D), theo thứ tự chỉ số vùng.
'use strict';
const fs = require('fs'), path = require('path');

const SP = require('../../paths.js').DATA;
const WF = path.join(SP, 'wf15');
const CONFIGS = {
  INS: {},
  G2: { reopt: { g2: 99, g2Targets: 8 }, lock: 'ratchet' },
};

function loadPrior(file, zoneIds) {
  const zpos = new Map(Array.from(zoneIds, (z, i) => [z, i]));
  const lines = fs.readFileSync(file, 'utf8').trim().split(/\r?\n/);
  const head = lines[0].split(',');
  const ix = k => { const i = head.indexOf(k); if (i < 0) throw new Error('prior csv: no column ' + k); return i; };
  const iD = ix('day'), iW = ix('win'), iS = ix('side'), iZ = ix('zone'), iN = ix('n');
  const M = new Map();
  for (const l of lines.slice(1)) {
    const v = l.split(','), key = v[iD] + '|' + v[iW];
    if (!M.has(key)) M.set(key, { O: new Array(zoneIds.length).fill(0), D: new Array(zoneIds.length).fill(0) });
    const z = zpos.get(Number(v[iZ]));
    if (z === undefined) throw new Error('prior csv: unknown zone ' + v[iZ]);
    if (v[iS] !== 'O' && v[iS] !== 'D') throw new Error('prior csv: side');
    M.get(key)[v[iS]][z] += Number(v[iN]);
  }
  return M;
}

module.exports = { WF, CONFIGS, loadPrior };
