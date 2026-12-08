// KIỂM TRA KẾT QUẢ CHẠY MẪU CỦA MÔ PHỎNG NHANH SO VỚI KẾT QUẢ ĐÃ LƯU.
// So các dòng kết quả vừa chạy trên các ô mẫu với expected.tsv (các dòng mà lần chạy làm khóa luận đã ghi cho cùng ô).
// Một dòng khớp khi chữ ký sig (SHA-256 của mã, trạng thái hoàn tất, xe, giờ hứa đầu, giờ đến và các lần đổi giờ của
// mọi khách) bằng chữ ký mong đợi.
// Chạy: node check_sample.js <expected.tsv> <driver> <thư mục chứa rows-*.ndjson> [<driver> <thư mục> ...]. In từng
// dòng equal / DIFFERS / no expected row và dòng tổng; mã thoát khác 0 nếu có dòng khác hoặc không có dòng mong đợi.
'use strict';
const fs = require('fs');
const path = require('path');

const [expectedFile, ...pairs] = process.argv.slice(2);
if (!expectedFile || pairs.length === 0 || pairs.length % 2) {
  console.error('usage: node check_sample.js <expected.tsv> <driver> <rows folder> [<driver> <rows folder> ...]');
  process.exit(2);
}

const expected = new Map();
const lines = fs.readFileSync(expectedFile, 'utf8').trim().split(/\r?\n/);
const head = lines.shift().split('\t');
for (const line of lines) {
  const r = Object.fromEntries(line.split('\t').map((v, i) => [head[i], v]));
  if (!expected.has(r.driver)) expected.set(r.driver, new Map());
  const key = [r.cell, r.config, r.arm, r.mode].join('|');
  if (!expected.get(r.driver).has(key)) expected.get(r.driver).set(key, new Set());
  expected.get(r.driver).get(key).add(r.sig);
}

let equal = 0, differ = 0, unknown = 0;
for (let i = 0; i < pairs.length; i += 2) {
  const [driver, dir] = [pairs[i], pairs[i + 1]];
  const want = expected.get(driver) || new Map();
  for (const f of fs.readdirSync(dir).filter(x => /^rows-\d+\.ndjson$/.test(x))) {
    for (const line of fs.readFileSync(path.join(dir, f), 'utf8').split('\n').filter(l => l.trim())) {
      const r = JSON.parse(line);
      const key = [r.cell, r.config, r.arm, r.mode].join('|');
      const sigs = want.get(key);
      if (!sigs) { unknown++; console.log(`  no expected row: ${driver} ${key}`); }
      else if (sigs.size === 1 && sigs.has(r.sig)) { equal++; console.log(`  equal   ${driver} ${key}  served ${r.served}, reversals ${r.visRev60}`); }
      else { differ++; console.log(`  DIFFERS ${driver} ${key}`); }
    }
  }
}
console.log(`sample check: ${equal} rows equal, ${differ} differ, ${unknown} without an expected row`);
process.exit(differ || unknown || equal === 0 ? 1 : 0);
