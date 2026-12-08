// ENGINE MÔ PHỎNG NHANH - "trái tim" của bộ mô phỏng JavaScript (thay cho việc chạy RideBound C# đầy đủ).
// Việc của file: chạy lại một cell (một ngày + một khung giờ) từ đầu đến cuối. Xe chạy trên đường, khách lần lượt đến;
// mỗi lần có khách chờ thì sinh các phương án chèn khách vào lộ trình từng xe, lọc phương án theo luật hứa giờ của
// nhánh (arm) đang thử, chọn kế hoạch cho cả đội (nhận nhiều khách nhất, rồi tổng chi phí chạy nhỏ nhất, hòa thì theo
// thứ hạng mã phương án như C#), cập nhật lộ trình và ghi lại giờ đã hứa cùng các lần đổi giờ của từng khách.
// Không dùng OR-Tools: mỗi lần chỉ có tối đa 2 khách mới nên kế hoạch được chọn bằng cách liệt kê. Để mặc định thì
// quyết định giống Runner của RideBound (đã đối chiếu từng khách với bản wf4/sim/sim.js).
//
// Gọi: simulate(P, opts) -> kết quả.
//   P     kịch bản đã chuẩn bị: N nút, T0 (ma trận thời gian đi gốc, ms), binMs (độ dài một khung giờ),
//         physFactor / snapOf (hệ số kẹt xe thật và "ảnh chụp" thời gian đi mà bộ điều phối nhìn thấy), snapHash,
//         reqs (khách, xếp theo giờ đến), fleet (xe), dwell (thời gian dừng mỗi điểm), drainTimerMs, clockGuardMs.
//   opts  arm (nhánh quyết định thật), shadowArms (nhánh bóng, chỉ chấm lại trên cùng tập phương án),
//         pairs (cặp nhánh cần đếm khác biệt), reopt (g2 = chuyển khách đang chờ sang xe khác; g1, dr = sắp xếp lại
//         trong cùng xe, mặc định tắt), lock (cách khóa giờ đón đã hứa), poolCap (số phương án giữ lại mỗi xe,
//         RideBound = 100), tieMode / reoptTie (cách chọn khi hòa), forecast (dự báo kẹt xe), sscore (bộ chấm điểm
//         chia sẻ cho nhánh Shadow), wallBudgetMs (giới hạn thời gian thật), trace.
// Trả về: { riders, rejected, requests, diag, fleet, shadowDiff, shadowAcceptDiff, pairs, arms, trace, fcCount }.
// riders là các khách đã được hứa (giờ hứa đầu p0, giờ đón và trả thật, các lần đổi giờ, sổ dời giờ...).
// Các hàm phụ được xuất ra cho script khác và test: armKey, parseArm, armOf (tên nhánh), admits (luật nhận phương án),
// charge (ghi sổ), treeSize.
'use strict';

// Tạo mã phương án (sha256) giống hệt C#, dùng để phân xử khi hai phương án hòa nhau.
const ID = require('../wf15emu/identity.js');

// Loại điểm dừng của lộ trình: 0 = đón khách, 1 = trả khách.
const PICK = 0, DROP = 1;

// Trạng thái của một khách: chưa xử lý, vừa được nhận ở lượt này, đã được nhận và chờ xe tới đón, đang trên xe, đã
// xong, bị từ chối.
const ST_PENDING = 0, ST_ACCEPTED = 1, ST_WAITING = 2, ST_ONBOARD = 3, ST_DONE = 4, ST_REJECTED = 5;

// Mỗi lần quyết định chỉ xét tối đa 2 khách mới (giống C#: maximumNewRequestsPerVehicle).
const MAX_NEW_REQUESTS = 2;

// Trần "khối lượng việc" sinh phương án của C#. Ở đây chỉ để đếm chẩn đoán (diag.workCapHits), không cắt bớt phương án.
const MAX_WORK_UNITS = 10000;

// Mã số của từng loại nhánh (luật hứa giờ), để so nhanh trong admits.
// Các họ nhánh: U = không giới hạn; RC, NC, OC, PS, DLHZ, DLS, RR = hạn mức cố định B; EO, EOHZ, RCE, NCE, OCE = hạn
// mức riêng của từng khách, B = alpha x slk (slk = độ dư của giờ trả lúc khách được hứa lần đầu); SHF, SHHZ, SHRC, SHNC
// = nhánh Shadow, hạn mức bSH tính từ điểm chia sẻ của khách. FZ = RC với B = 0.
// Hậu tố HZ = thêm "sàn giữ nguyên lộ trình" (Hoerl-Zwick): luôn được giữ giờ trả của lộ trình hiện tại dù nó đã muộn
// hơn hạn mức.
const ARM_CODES = { U: 0, RC: 1, PS: 2, DLHZ: 3, DLS: 4, NC: 5, OC: 6, RR: 7, FZ: 1, EO: 8, EOHZ: 9, RCE: 10, NCE: 11, OCE: 12, SHF: 13, SHHZ: 14, SHRC: 15, SHNC: 16 };

// Hạn mức dời giờ riêng của một khách theo kiểu Elmi: alpha x slk, làm tròn ms.
const brOf = (A, r) => Math.round(A.alpha * r.slk);

// Tên ngắn của một nhánh, dùng làm khóa trong kết quả. Ví dụ EOHZ35 (alpha 35%), RC60 (B 60 giây), SHRC71 (x 71%).
function armKey(a) {
  if (a.key) return a.key;
  if (a.name === 'U') return 'U';
  if (a.name === 'FZ') return 'FZ';
  if (a.name === 'RR') return `RR${a.rho}_${a.B / 1000}`;
  if (a.alpha !== undefined) return a.name + Math.round(a.alpha * 100);
  if (a.x !== undefined) return a.name + Math.round(a.x * 100);
  return a.name + a.B / 1000;
}

// Ngược lại của armKey: đọc tên như "RCE35" thành cấu hình nhánh { key, name, alpha / x / B, ... }.
function parseArm(key) {
  if (key === 'U') return { key, name: 'U', B: 0 };
  if (key === 'FZ') return { key, name: 'FZ', B: 0 };
  let m = /^RR([0-9.]+)_(\d+)$/.exec(key);
  if (m) return { key, name: 'RR', rho: Number(m[1]), B: Number(m[2]) * 1000 };
  m = /^(EOHZ|EO|RCE|NCE|OCE)([0-9]+)$/.exec(key);
  if (m) return { key, name: m[1], alpha: Number(m[2]) / 100, B: 0 };
  m = /^(SHHZ|SHRC|SHNC|SHF)([0-9]+)$/.exec(key);
  if (m) return { key, name: m[1], x: Number(m[2]) / 100, B: 0 };
  m = /^(RC|PS|DLHZ|DLS|NC|OC)(\d+)$/.exec(key);
  if (!m) throw new Error('bad arm key ' + key);
  return { key, name: m[1], B: Number(m[2]) * 1000 };
}

// Luật nhận phương án: với khách r đã được hứa, giờ trả mới p có được nhánh A chấp nhận không.
// e = giờ trả nếu giữ nguyên lộ trình hiện tại, c = p - e là mức dời do quyết định. Sổ của khách: Labs = tổng |dời|,
// net = tổng dời ròng, pos = tổng dời muộn, neg = tổng dời sớm, p0 = giờ hứa đầu.
function admits(A, r, p, e) {
  const c = p - e;
  switch (A.code) {
    case 0: return true;  // U: không giới hạn
    case 1: return r.Labs + Math.abs(c) <= A.B;  // RC: tổng |dời| đã dùng + lần này <= B
    case 2: return Math.abs(c) <= A.B;  // PS: mỗi lần dời <= B
    case 3: return p <= Math.max(r.p0 + A.B, e);  // DLHZ: không muộn quá p0 + B, trừ khi giữ nguyên lộ trình đã muộn hơn (e)
    case 4: return p <= r.p0 + A.B;  // DLS: không muộn quá p0 + B (chặt)
    case 5: return r.net + c <= A.B;  // NC: tổng dời ròng (dời sớm được hoàn lại) <= B
    case 6: return r.pos + (c > 0 ? c : 0) <= A.B;  // OC: chỉ tính các lần dời muộn, tổng <= B
    case 7: return r.pos + (c > 0 ? c : 0) + A.rho * (r.neg + (c < 0 ? -c : 0)) <= A.B;  // RR: dời muộn + rho x dời sớm <= B
    case 8: return p <= r.p0 + brOf(A, r);  // EO: như DLS, B riêng từng khách (alpha x slk)
    case 9: return p <= Math.max(r.p0 + brOf(A, r), e);  // EOHZ: như DLHZ, B riêng từng khách
    case 10: return r.Labs + Math.abs(c) <= brOf(A, r);  // RCE: như RC, B riêng từng khách
    case 11: return r.net + c <= brOf(A, r);  // NCE: như NC, B riêng từng khách
    case 12: return r.pos + (c > 0 ? c : 0) <= brOf(A, r);  // OCE: như OC, B riêng từng khách
    case 13: return p <= r.p0 + r.bSH;  // SHF: như DLS với B = bSH (Shadow)
    case 14: return p <= Math.max(r.p0 + r.bSH, e);  // SHHZ: như DLHZ với B = bSH
    case 15: return r.Labs + Math.abs(c) <= r.bSH;  // SHRC: như RC với B = bSH
    case 16: return r.net + c <= r.bSH;  // SHNC: như NC với B = bSH
    default: throw new Error('arm code');
  }
}

// Ghi sổ sau khi một lần đổi giờ được công bố: cộng mức dời c vào các sổ Labs, net, pos, neg của khách.
function charge(r, c) { r.Labs += Math.abs(c); r.net += c; if (c > 0) r.pos += c; else r.neg -= c; }

// Điền đủ giá trị mặc định cho một nhánh: khóa, mã số, B (FZ luôn 0), rho (mặc định 1).
function armOf(a) { return { ...a, key: armKey(a), code: ARM_CODES[a.name], B: a.name === 'FZ' ? 0 : (a.B || 0), rho: a.rho === undefined ? 1 : a.rho }; }

// Ước lượng khối lượng việc của một gốc lộ trình có n điểm dừng sửa được và q khách mới (công thức của C#). Chỉ dùng để
// chẩn đoán trần việc.
function treeSize(n, q) {
  const P1 = (n + 1) * (n + 2) / 2, P2 = (n + 3) * (n + 4) / 2;
  return q === 0 ? 1 : q === 1 ? 2 + P1 : 1 + 2 * (1 + P1) + P1 * (1 + P2);
}

// Chạy mô phỏng một cell từ đầu đến hết rồi trả kết quả (vào / ra xem đầu file).
function simulate(P, opts = {}) {
  // ===== KHỞI TẠO: nhánh, tùy chọn, trạng thái khách và xe, bộ đếm =====

  // Lấy từ kịch bản P: số nút, ma trận thời gian đi gốc, danh sách khách, thời gian dừng mỗi điểm.
  const { N, T0, reqs, dwell } = P;
  const BIN = P.binMs;
  const arm0 = opts.arm || { name: 'U', B: 0 };

  // arms[0] là nhánh quyết định thật; các nhánh sau là nhánh bóng, chỉ chấm lại trên cùng tập phương án.
  const arms = [arm0, ...(opts.shadowArms || [])].map(armOf);
  if (arms.length > 30) throw new Error('too many arms');
  for (const a of arms) if (a.code === undefined) throw new Error('unknown arm ' + a.name);

  // Bộ chấm điểm chia sẻ của Shadow: score(ctx) tính điểm S, classOf(r) chia khách thành 0 = được bảo đảm, 1 = được
  // phép dời giờ.
  const SSC = opts.sscore || null;
  const HAS_SH = arms.some(a => a.code >= 13 && a.code <= 16);
  if (HAS_SH && !SSC) throw new Error('Shadow arms (SHF/SHHZ/SHRC/SHNC) need opts.sscore');
  if (HAS_SH && typeof SSC.classOf !== 'function') throw new Error('Shadow arms need opts.sscore.classOf');
  if (SSC && typeof SSC.score !== 'function') throw new Error('opts.sscore.score must be a function');
  const TA = arms[0];

  // Hạn mức dời giờ của một khách theo nhánh quyết định thật (TA), dùng khi chấm điểm chia sẻ để biết khách đi chung
  // còn dời được bao nhiêu.
  const budgetForScore = j => (TA.code === 0 ? Infinity : (TA.code >= 13 && TA.code <= 16) ? j.bSH : (TA.code >= 8 && TA.code <= 12) ? brOf(TA, j) : TA.B);

  // Vị trí của từng nhánh theo khóa; vị trí này cũng là số bit của nhánh trong mặt nạ (mask) của phương án.
  const armIdx = new Map(arms.map((a, i) => [a.key, i]));

  // Các cặp nhánh cần đếm: trên cùng một trạng thái, bao nhiêu lần hai nhánh lọc phương án, chọn kế hoạch hoặc nhận số
  // khách khác nhau.
  const pairs = (opts.pairs || []).map(([x, y]) => {
    if (!armIdx.has(x) || !armIdx.has(y)) throw new Error(`pair ${x}/${y} not among arms`);
    return { key: x + '|' + y, i: armIdx.get(x), j: armIdx.get(y), decisions: 0, pruneDiff: 0, selDiff: 0, acceptDiff: 0 };
  });

  // Cài đặt sắp xếp lại: g2 = chuyển khách đang chờ sang xe khác (tối đa g2 khách mỗi xe, tối đa g2Targets xe đích); g1
  // = đặt lại cặp đón - trả của khách chờ trong cùng xe; dr = dời điểm trả trong cùng xe. Giá trị 0 là tắt.
  const ro = Object.assign({ g1: 0, dr: 0, g2: 0, g2Targets: Infinity, rootPairs: true }, opts.reopt || {});
  const reoptOn = ro.g1 > 0 || ro.dr > 0 || ro.g2 > 0;

  // Cách khóa giờ đón đã hứa: exact = giờ đón dự kiến không được đổi (RideBound); ratchetFloor, ratchet = không được
  // đón muộn hơn giờ dự kiến (ratchetFloor có thêm mức sàn); none = không khóa.
  const lockMode = opts.lock || 'exact';
  const LOCK = { exact: 0, ratchetFloor: 1, ratchet: 2, none: 3 }[lockMode];
  if (LOCK === undefined) throw new Error('bad lock ' + lockMode);

  // Số phương án tối đa giữ lại cho mỗi xe, kể cả phương án giữ nguyên (RideBound: 100; khi bật sắp xếp lại thì không
  // giới hạn).
  const poolCap = opts.poolCap !== undefined ? opts.poolCap : (reoptOn ? Infinity : 100);

  // Khi các kế hoạch hòa nhau: ưu tiên kế hoạch ít phải sắp xếp lại lộ trình, rồi mới đến thứ hạng mã.
  const preferKeep = (opts.reoptTie || 'prefer-keep') === 'prefer-keep';
  const nR = reqs.length;

  // Hồ sơ từng khách: trạng thái, xe, giờ hứa đầu (p0, pk0), giờ đang công bố (pubP, pubPk), các sổ dời giờ (Labs, net,
  // pos, neg), các lần đổi giờ (revs, zs, cs), giờ đón và trả thật (pickup, A), điểm chia sẻ (sS, aSH, bSH).
  const R = reqs.map((q, i) => ({
    i, q, state: ST_PENDING, veh: -1,
    t0: NaN, p0: NaN, pk0: NaN, pubP: NaN, pubPk: NaN, hasPromise: false,
    Labs: 0, net: 0, pos: 0, neg: 0, slk: NaN,
    k: 0, S: 0, M: 0, zs: [], notif: 0, maxPost: 0, revCount: 0, cs: [], revs: [], switches: 0,
    pickup: NaN, A: NaN, latePickup: false,
    sS: NaN, sSw: NaN, sSd: NaN, sInst: 0, aSH: -1, bSH: NaN, swP: -1,
  }));

  // Trạng thái từng xe: vị trí (đang ở một nút, hoặc đang trên cạnh from -> to và đã đi được phi), lộ trình còn lại
  // (route), tải (load), thời điểm hết dừng (busyUntil), khách trên xe (onboard), phiên bản kế hoạch, các điểm đã đi
  // qua (executed), quãng đường đã chạy (moveMs, loadedMoveMs).
  const V = P.fleet.map((f, vi) => ({ vi, id: f.id, idStr: P.vehIdStr[vi], cap: f.capacity, pos: { node: f.node, from: -1, to: -1, phi: 0 }, route: [], load: 0, busyUntil: -Infinity, onboard: [], planVersion: 0, executed: [], moveMs: 0, loadedMoveMs: 0 }));

  // Thứ tự xe theo mã chuỗi, dùng khi hòa để so mã phương án lần lượt từng xe.
  const vehOrder = V.slice().sort((a, b) => (a.idStr < b.idStr ? -1 : 1));

  // Các bộ đếm chẩn đoán: số lần quyết định, số lần chạm trần việc hoặc trần phương án, số phương án, số lần hòa, số
  // lần chuyển khách...
  const diag = { decisions: 0, genDecisions: 0, workCapHits: 0, workCapHitsBase: 0, vehDecisions: 0, poolCapHits: 0, poolOver100: 0, maxSuffix: 0, microsteps: 0, deferred: 0, forcedVehicleDecisions: 0, tieDecisions: 0, tieBreaksByIdentity: 0, relocations: 0, reoptChosen: 0, reoptChosenG1: 0, reoptChosenDR: 0, candidates: 0, roots: 0, maxPool: 0, rootOnly: 0, rootOnlyLockOk: 0, rootOnlyCheaper: 0, rootOnlyCheaperLockOk: 0 };

  // Đếm số lần mỗi nhánh bóng chọn kế hoạch khác, hoặc nhận số khách khác, so với nhánh quyết định thật.
  const shadowDiff = {}, shadowAcceptDiff = {};

  // Nhật ký từng quyết định (chỉ ghi khi bật opts.trace).
  const trace = opts.trace ? [] : null;

  // Hệ số kẹt xe thật (vật lý) của khung giờ bin khi xe xuất phát từ nút from.
  const physF = (bin, from) => P.physFactor(bin, from);

  // Nếu kịch bản có ma trận thời gian đi thật theo từng khung giờ thì dùng nó; không thì lấy T0 x hệ số kẹt xe (giữ
  // đúng thứ tự phép tính của bản gốc để kết quả khớp từng bit).
  const PM = P.physMat ? b => P.physMat(b) : null;

  // Khung giờ (bin) chứa thời điểm t.
  const binOf = t => Math.floor(t / BIN);

  // Dự báo kẹt xe vòng kín: khi bật, bộ điều phối tính mỗi chặng theo hệ số dự báo của các khung giờ sau, thay vì giữ
  // nguyên "ảnh chụp" hiện tại. prof = hồ sơ hệ số theo từng khung.
  const FC = opts.forecast || null;
  const fprof = FC ? FC.prof : null, fH = FC ? FC.prof.length - 1 : 0;

  // fb0, fl0: khung giờ và hệ số dự báo tại thời điểm đang quyết định (được đặt lại ở đầu mỗi lần decide).
  let fb0 = 0, fl0 = 1;

  // legF(time, w): giờ đến sau một chặng cần w ms (theo ảnh chụp) bắt đầu lúc time. Đi qua từng khung giờ: khung sau đi
  // chậm hay nhanh hơn theo tỷ số hệ số dự báo so với khung hiện tại. Làm tròn ms từng chặng vì SimTime của RideBound
  // là số nguyên ms.
  const legF = FC ? (time, w) => {
    if (w <= 0) return time + w;
    let tt = time, rem = w;
    for (let g = 0; g < 100000; g++) {
      const b = Math.floor(tt / BIN);
      const wt = b === fb0 ? 1 : fprof[Math.min(b, fH)] / fl0;
      const seg = (b + 1) * BIN - tt, cov = seg / wt;
      if (cov >= rem) return Math.round(tt + rem * wt);
      rem -= cov; tt = (b + 1) * BIN;
    }
    throw new Error('legF did not converge');
  } : null;

  // clipPk: cắt giờ đón công bố, không cho vượt hạn đón muộn nhất (latest) của khách.
  const clipPk = !!(FC && FC.clipPickup);

  // fcCount: đếm số lần giờ đón dự báo vượt hạn (lúc hứa đầu / lúc đổi giờ) và số lần bị cắt.
  const fcCount = { quoteBeyondInitial: 0, quoteBeyondRevision: 0, clippedInitial: 0, clippedRevision: 0 };

  // ===== XE CHẠY THẬT (phía FleetPy, thời gian đi đổi theo khung giờ) =====

  // Còn bao lâu nữa xe v tới "mốc" kế tiếp: hết thời gian dừng, hoặc tới điểm dừng đầu của lộ trình. Xe rảnh thì trả
  // Infinity.
  function timeToNextBoundary(v, t) {
    if (v.busyUntil > t + 1e-9) return v.busyUntil - t;
    if (v.route.length === 0) return Infinity;
    const b = binOf(t);
    const s = v.route[0].node;
    const p = v.pos;
    if (PM) {
      const M = PM(b);
      if (p.from < 0) return p.node === s ? 0 : M[p.node * N + s];
      return (1 - p.phi) * M[p.from * N + p.to] + (p.to === s ? 0 : M[p.to * N + s]);
    }
    if (p.from < 0) return p.node === s ? 0 : T0[p.node * N + s] * physF(b, p.node);
    const rem = (1 - p.phi) * T0[p.from * N + p.to] * physF(b, p.from);
    return rem + (p.to === s ? 0 : T0[p.to * N + s] * physF(b, p.to));
  }

  // Xử lý các điểm dừng mà xe đang đứng ngay tại nút: đón khách (khách lên xe, ghi giờ đón, đánh dấu nếu đón muộn quá
  // hạn) hoặc trả khách (ghi giờ đến A), rồi bắt đầu thời gian dừng dwell.
  function processStops(v, t) {
    while (v.route.length && v.pos.from < 0 && v.route[0].node === v.pos.node && !(v.busyUntil > t + 1e-9)) {
      const s = v.route.shift();
      v.executed.push(s);
      const r = R[s.r];
      if (s.kind === PICK) {
        r.state = ST_ONBOARD; r.pickup = Math.round(t); v.load += r.q.party || 1; v.onboard.push(s.r);
        if (r.pickup > r.q.latest) r.latePickup = true;
      } else {
        r.state = ST_DONE; r.A = Math.round(t); v.load -= r.q.party || 1; v.onboard.splice(v.onboard.indexOf(s.r), 1);
      }
      if (dwell > 0) v.busyUntil = t + dwell;
    }
  }

  // Cho xe v chạy thật từ thời điểm t đến tn theo thời gian đi vật lý: cập nhật vị trí (phi), cộng quãng đường chạy,
  // tới điểm dừng thì gọi processStops. Báo lỗi nếu chạy lố điểm dừng.
  function advance(v, t, tn) {
    let dt = tn - t;
    const b = binOf(t);
    if (v.busyUntil > t + 1e-9) {
      if (v.busyUntil <= tn + 1e-6) { dt = tn - v.busyUntil; v.busyUntil = -Infinity; processStops(v, tn); if (dt <= 1e-9) return; }
      else return;
    }
    if (v.route.length === 0) return;
    const s = v.route[0].node;
    const p = v.pos;
    if (p.from < 0) {
      if (p.node === s) { processStops(v, tn); return; }
      p.from = p.node; p.to = s; p.phi = 0; p.node = -1;
    }
    const full = PM ? PM(b)[p.from * N + p.to] : T0[p.from * N + p.to] * physF(b, p.from);
    const need = (1 - p.phi) * full;
    if (dt < need - 1e-6) { p.phi += dt / full; v.moveMs += dt; if (v.load) v.loadedMoveMs += dt; return; }
    v.moveMs += need; if (v.load) v.loadedMoveMs += need;
    dt -= need;
    const at = p.to;
    p.node = at; p.from = -1; p.to = -1; p.phi = 0;
    if (at === s) {
      if (dt > 1e-3) throw new Error(`overshoot ${dt} at stop`);
      processStops(v, tn);
      return;
    }
    const full2 = PM ? PM(b)[at * N + s] : T0[at * N + s] * physF(b, at);
    if (dt >= full2 - 1e-6) {
      if (dt - full2 > 1e-3) throw new Error('overshoot after pass-through');
      v.moveMs += dt; if (v.load) v.loadedMoveMs += dt;
      p.node = s; processStops(v, tn); return;
    }
    if (dt > 1e-9) { p.from = at; p.to = s; p.phi = dt / full2; p.node = -1; v.moveMs += dt; if (v.load) v.loadedMoveMs += dt; }
  }

  // ===== GÓC NHÌN CỦA BỘ ĐIỀU PHỐI (Runner) =====

  // Điểm xuất phát mà bộ điều phối "thấy" của xe v lúc tEval: đang dừng thì tính hết thời gian dừng; đang giữa hai nút
  // thì coi như vừa tới nút kế (cộng phần cạnh còn lại theo ảnh chụp snap, làm tròn lên ms).
  function startOf(v, tEval, snap) {
    const p = v.pos;
    let node, time = tEval;
    if (v.busyUntil > tEval) time = Math.round(v.busyUntil);
    if (p.from < 0) node = p.node;
    else {
      let pm = Math.floor(p.phi * 1000 + 1e-9);
      if (p.phi <= 0) node = p.from;
      else if (pm >= 1000) node = p.to;
      else {
        pm = Math.max(pm, 1);
        const x = snap[p.from * N + p.to] * (1000 - pm);
        const remMs = Math.floor(x / 1000) + (x % 1000 === 0 ? 0 : 1);
        time = legF ? legF(time, remMs) : time + remMs;
        node = p.to;
      }
    }
    return { node, time };
  }

  // Bộ đệm dùng chung: giờ đón (tmpPk) và giờ trả (tmpDr) của từng khách do project hoặc evalCand vừa chiếu.
  const tmpPk = new Float64Array(nR), tmpDr = new Float64Array(nR);

  // Chiếu giờ đến từng điểm dừng của một lộ trình, không kiểm tra ràng buộc. Ghi vào tmpPk, tmpDr và trả giờ hoàn
  // thành. Dùng cho lộ trình giữ nguyên, công bố giờ và hồ sơ giữ phương án.
  function project(v, stops, st, snap) {
    let time = st.time, cur = st.node;
    for (let k = 0; k < stops.length; k++) {
      const s = stops[k];
      const arr = legF ? (cur === s.node ? time : legF(time, snap[cur * N + s.node])) : time + (cur === s.node ? 0 : snap[cur * N + s.node]);
      let ss;
      if (s.kind === PICK) { ss = arr < R[s.r].q.earliest ? R[s.r].q.earliest : arr; tmpPk[s.r] = ss; }
      else { ss = arr; tmpDr[s.r] = ss; }
      time = ss + dwell;
      cur = s.node;
    }
    return time;
  }

  // EV: kết quả phụ của lần evalCand gần nhất: lockOk (khóa giờ đón đã hứa có giữ được không), nd (số điểm trả của
  // khách đã hứa), slack.
  const EV = { lockOk: true, nd: 0, slack: null };

  // dropR, dropP: các khách đã hứa và giờ trả mới của họ trong phương án vừa chấm (gateMask dùng). localSlack, waitArr:
  // bộ đệm tính slack.
  const dropR = new Int32Array(4096), dropP = new Float64Array(4096);
  const localSlack = [], waitArr = [];
  let ePk, eDr;

  // Kiểm tra chặt một phương án (lộ trình mới) của xe v. Trả -1 nếu vi phạm ràng buộc cứng (đón quá hạn latest, quá
  // tải, ngồi xe quá maxRide); không thì trả giờ hoàn thành. Đồng thời ghi vào EV: lockOk, giờ trả của khách đã hứa
  // (dropR, dropP, nd) và slack.
  function evalCand(v, stops, st, snap, wantSlack) {
    let time = st.time, cur = st.node, load = v.load, lockOk = true, nd = 0;
    const len = stops.length;
    for (let k = 0; k < len; k++) {
      const s = stops[k];
      const r = R[s.r];
      const arr = legF ? (cur === s.node ? time : legF(time, snap[cur * N + s.node])) : time + (cur === s.node ? 0 : snap[cur * N + s.node]);
      let ss;
      if (s.kind === PICK) {
        if (arr > r.q.latest) return -1;
        ss = arr < r.q.earliest ? r.q.earliest : arr;
        load += r.q.party || 1;
        if (load > v.cap) return -1;
        tmpPk[s.r] = ss;
        if (wantSlack) { localSlack[k] = r.q.latest - arr; waitArr[k] = ss - arr; }
        if (lockOk && r.hasPromise && r.state === ST_WAITING) {
          const e = ePk[s.r];
          if (LOCK === 0) { if (ss !== e) lockOk = false; }
          else if (LOCK === 1) { if (ss > e || ss < Math.min(r.pubPk, e)) lockOk = false; }
          else if (LOCK === 2) { if (ss > e) lockOk = false; }
        }
      } else {
        ss = arr;
        const pt = r.state === ST_ONBOARD ? r.pickup : tmpPk[s.r];
        if (ss - pt > r.q.maxRide) return -1;
        load -= r.q.party || 1;
        tmpDr[s.r] = ss;
        if (wantSlack) { localSlack[k] = r.q.maxRide - (ss - pt); waitArr[k] = 0; }
        if (r.hasPromise) { dropR[nd] = s.r; dropP[nd] = ss; nd++; }
      }
      time = ss + dwell;
      cur = s.node;
    }
    EV.lockOk = lockOk; EV.nd = nd;

    // Độ dư (slack) của phương án, tính từ cuối về đầu: mỗi điểm dừng còn dư bao nhiêu ms trước khi vi phạm hạn (giống
    // ForwardSlackProfile của C#). Dùng để xếp hạng khi phải giữ bớt phương án.
    if (wantSlack) {
      let cert = null;
      for (let k = len - 1; k >= 0; k--) {
        const prop = cert === null ? null : waitArr[k] + cert;
        cert = prop === null ? localSlack[k] : Math.min(localSlack[k], prop);
      }
      EV.slack = cert;
    } else EV.slack = null;
    return time;
  }

  // Mặt nạ bit cho phương án vừa chấm bằng evalCand: bit thứ ai = 1 nếu nhánh ai nhận phương án (khóa giờ đón giữ được
  // và mọi giờ trả của khách đã hứa qua luật admits).
  function gateMask() {
    if (!EV.lockOk) return 0;
    let mask = 0;
    for (let ai = 0; ai < arms.length; ai++) {
      const A = arms[ai];
      let ok = true;
      for (let k = 0; k < EV.nd && ok; k++) {
        if (!admits(A, R[dropR[k]], dropP[k], eDr[dropR[k]])) ok = false;
      }
      if (ok) mask |= 1 << ai;
    }
    return mask;
  }

  // ePk, eDr: giờ đón và trả của mỗi khách nếu giữ nguyên lộ trình (e, chụp ở đầu mỗi lần decide). pPk, pDr: giờ sau
  // khi áp kế hoạch (p).
  ePk = new Float64Array(nR).fill(NaN); eDr = new Float64Array(nR).fill(NaN);
  const pPk = new Float64Array(nR).fill(NaN), pDr = new Float64Array(nR).fill(NaN);

  // Mã phương án giống C# (từ xe, giờ, ảnh chụp mạng, phiên bản kế hoạch, các khách mới, các điểm đã đi và lộ trình),
  // dùng để phân xử khi hòa. isNoOp = phương án giữ nguyên.
  function candId(vi, stops, isNoOp, add, tEval) {
    const v = V[vi];
    return ID.candidateId(v.idStr, tEval, P.snapHash(binOf(tEval)), isNoOp ? v.planVersion : v.planVersion + 1,
      v.executed.length, add.map(ri => R[ri].q.rq), v.executed, stops);
  }

  // ===== SINH VÀ GIỮ PHƯƠNG ÁN =====

  // Khi một xe có quá nhiều phương án (hơn poolCap), giữ lại tối đa poolCap - 1 phương án theo cách của
  // CandidatePortfolioRetainer: xếp hạng, rồi theo từng nhóm khách chọn phương án đầu bảng và phương án ít xáo trộn lộ
  // trình nhất.
  function retainPortfolio(v, pool, st, snap, tEval) {
    // Mã phương án (tính khi cần rồi nhớ lại).
    const idOf = c => (c.id || (c.id = candId(v.vi, c.route, false, c.add, tEval)));

    // Xếp hạng: nhiều khách hơn trước, rồi chi phí thấp hơn, rồi độ dư (slack) lớn hơn, cuối cùng theo mã phương án.
    const rankCmp = (a, b) => (b.add.length - a.add.length) || (a.cost - b.cost)
      || ((a.slack === null ? 0 : 1) - (b.slack === null ? 0 : 1)) || ((b.slack || 0) - (a.slack || 0))
      || (idOf(a) < idOf(b) ? -1 : idOf(a) > idOf(b) ? 1 : 0);
    const ranked = pool.slice().sort(rankCmp);
    ranked.forEach((c, i) => { c.rank = i; });

    // Lộ trình hiện tại làm mốc: ghi giờ bắt đầu từng điểm dừng để đo mỗi phương án làm xáo trộn bao nhiêu.
    const baseStops = v.route;
    project(v, baseStops, st, snap);
    const baseStart = new Map();
    baseStops.forEach(s => baseStart.set(s.sid, s.kind === PICK ? tmpPk[s.r] : tmpDr[s.r]));
    const baseIds = new Set(baseStops.map(s => s.sid));

    // Hồ sơ xáo trộn của một phương án (càng nhỏ càng ít xáo trộn): [-số điểm đầu lộ trình giữ nguyên, số điểm đón chèn
    // trước, mức dời giờ lớn nhất, tổng dời giờ, số điểm bị dời, số điểm chèn trước].
    const profileOf = c => {
      if (c.prof) return c.prof;
      let prefix = 0;
      while (prefix < baseStops.length && prefix < c.route.length && baseStops[prefix].sid === c.route[prefix].sid) prefix++;
      let insBefore = 0, insBeforePick = 0, insBeforeStops = 0;
      for (const s of c.route) {
        if (!baseIds.has(s.sid)) { insBefore++; continue; }
        insBeforeStops += insBefore;
        if (s.kind === PICK) insBeforePick += insBefore;
      }
      project(v, c.route, st, snap);
      let maxShift = 0, totShift = 0, shifted = 0;
      for (const s of baseStops) {
        if (!c.route.includes(s)) continue;
        const after = s.kind === PICK ? tmpPk[s.r] : tmpDr[s.r];
        const sh = Math.abs(baseStart.get(s.sid) - after);
        if (sh > maxShift) maxShift = sh;
        totShift += sh; if (sh > 0) shifted++;
      }
      return (c.prof = [-prefix, insBeforePick, maxShift, totShift, shifted, insBeforeStops]);
    };

    // So hai phương án theo hồ sơ xáo trộn, hòa thì theo thứ hạng.
    const profCmp = (a, b) => { const x = profileOf(a), y = profileOf(b); for (let i = 0; i < 6; i++) if (x[i] !== y[i]) return x[i] - y[i]; return a.rank - b.rank; };

    // Số chỗ giữ lại là poolCap - 1 (một chỗ dành cho phương án giữ nguyên).
    const slots = poolCap - 1;
    const kept = [], keptSet = new Set();
    const add = c => { if (kept.length < slots && !keptSet.has(c)) { keptSet.add(c); kept.push(c); } };

    // Giữ theo từng bậc số khách nhận (nhiều khách trước): mỗi nhóm cùng tập khách lấy phương án đầu bảng, rồi phương
    // án ít xáo trộn nhất, rồi bổ sung theo thứ hạng cho đủ chỗ.
    const tiers = [...new Set(ranked.map(c => c.add.length))].sort((a, b) => b - a);
    for (const tier of tiers) {
      const members = ranked.filter(c => c.add.length === tier);
      const groups = new Map();
      for (const c of members) { const key = c.add.map(ri => R[ri].q.rq).sort().join('|'); if (!groups.has(key)) groups.set(key, []); groups.get(key).push(c); }
      const gl = [...groups.values()].sort((a, b) => a[0].rank - b[0].rank);
      for (const g of gl) add(g[0]);
      for (const g of gl) add(g.slice().sort(profCmp)[0]);
      for (const c of members) add(c);
      if (kept.length === slots) break;
    }
    return kept;
  }

  // Mọi cách chèn cặp điểm đón sp và trả sd vào lộ trình src (đón trước trả), giữ nguyên thứ tự các điểm cũ.
  function insertionsOf(src, sp, sd) {
    const len = src.length, res = [];
    for (let i = 0; i <= len; i++) {
      for (let j = i + 1; j <= len + 1; j++) {
        const out = new Array(len + 2);
        let a = 0;
        for (let k = 0; k < len + 2; k++) out[k] = k === i ? sp : k === j ? sd : src[a++];
        res.push(out);
      }
    }
    return res;
  }

  // Vân tay của lộ trình (nối mã các điểm dừng), dùng để loại phương án trùng.
  const fpOf = route => { let s = ''; for (const x of route) s += x.code + ','; return s; };

  // Hai lộ trình giống hệt nhau (cùng các điểm dừng, cùng thứ tự).
  const sameRoute = (a, b) => a.length === b.length && a.every((x, i) => x === b[i]);

  // Các "gốc" lộ trình thay thế của xe v khi bật sắp xếp lại (g1, dr), ngoài gốc giữ nguyên. Mỗi gốc cũng được chèn
  // khách mới như gốc thường.
  function reoptRoots(v) {
    const roots = [];
    const seen = new Set([fpOf(v.route)]);

    // push: thêm một gốc nếu lộ trình đó chưa có (so bằng vân tay).
    const push = (route, rep) => { const fp = fpOf(route); if (seen.has(fp)) return; seen.add(fp); roots.push({ route, rep }); };
    const route = v.route;

    // g1: với mỗi khách đã nhận nhưng chưa được đón của xe: gỡ khách khỏi lộ trình rồi chèn lại ở mọi vị trí.
    if (ro.g1 > 0) {
      const elig = [];
      route.forEach((s, idx) => { if (s.kind === PICK) { const r = R[s.r]; if ((r.state === ST_ACCEPTED || r.state === ST_WAITING) && r.veh === v.vi) elig.push({ ri: s.r, idx }); } });
      elig.sort((a, b) => a.idx - b.idx || (R[a.ri].q.rq < R[b.ri].q.rq ? -1 : 1));
      for (const { ri } of elig.slice(0, ro.g1)) {
        const q = R[ri].q;
        const without = route.filter(s => s.r !== ri);
        for (const cand of insertionsOf(without, q.stopP, q.stopD)) if (!sameRoute(cand, route)) push(cand, { type: 'G1', ri });
      }
    }

    // dr: với mỗi điểm trả trong lộ trình: dời điểm trả sang các vị trí khác sau điểm đón.
    if (ro.dr > 0) {
      const elig = [];
      route.forEach((s, idx) => { if (s.kind === DROP) elig.push({ ri: s.r, idx }); });
      elig.sort((a, b) => a.idx - b.idx || (R[a.ri].q.rq < R[b.ri].q.rq ? -1 : 1));
      for (const { ri } of elig.slice(0, ro.dr)) {
        const sd = R[ri].q.stopD;
        const without = route.filter(s => s !== sd);
        const pIdx = without.indexOf(R[ri].q.stopP);
        for (let pos = pIdx + 1; pos <= without.length; pos++) {
          const cand = without.slice(0, pos).concat([sd], without.slice(pos));
          if (!sameRoute(cand, route)) push(cand, { type: 'DR', ri });
        }
      }
    }
    return roots;
  }

  // Khóa nhóm phương án theo khách nhận thêm: "-" = không nhận ai (giữ nguyên), "0" = khách thứ nhất, "1" = khách thứ
  // hai, "01" = cả hai.
  const keyOfAdd = (add, Q) => (add.length === 0 ? '-' : add.length === 2 ? '01' : (add[0] === Q[0].i ? '0' : '1'));

  // Bộ đếm mã nội bộ (uid) của phương án, khác với mã băm candId.
  let uidCounter = 0;

  // ===== MỘT LẦN RA QUYẾT ĐỊNH ĐIỀU PHỐI =====

  // Một lần quyết định tại thời điểm t (tương đương một vòng DispatchStep của RideBound). Các bước: chụp trạng thái,
  // chọn tối đa 2 khách chờ, sinh phương án cho từng xe (và G2), chọn kế hoạch cho từng nhánh, áp kế hoạch của nhánh
  // quyết định thật, công bố lại giờ cho khách đã hứa, rồi mở lời hứa đầu cho khách được nhận ở vòng trước (toOpen).
  // Trả về các khách vừa được nhận ở vòng này.
  function decide(t, toOpen) {
    diag.decisions++;
    const tEval = Math.round(t);
    const bin = binOf(t);
    const snap = P.snapOf(bin);
    if (FC) { fb0 = bin; fl0 = fprof[Math.min(bin, fH)]; }

    // Chụp trạng thái từng xe: điểm xuất phát (starts), giờ đón và trả dự kiến nếu giữ nguyên lộ trình (ePk, eDr), chi
    // phí giữ nguyên (keepCost = thời gian hoàn thành lộ trình hiện tại - tEval).
    const starts = [], keepCost = [];
    for (const v of V) {
      const st = startOf(v, tEval, snap);
      starts.push(st);
      const end = project(v, v.route, st, snap);
      keepCost.push(end - tEval);
      for (const s of v.route) { if (s.kind === PICK) ePk[s.r] = tmpPk[s.r]; else eDr[s.r] = tmpDr[s.r]; }
      for (const ri of v.onboard) ePk[ri] = R[ri].pickup;
    }

    // Chọn tối đa 2 khách đang chờ để xét (đã đến, chưa xử lý): hạn đón muộn nhất sớm hơn trước, rồi giờ đến, rồi mã.
    const pending = [];
    for (const r of R) if (r.state === ST_PENDING && r.q.arrival <= tEval) pending.push(r);
    pending.sort((a, b) => a.q.latest - b.q.latest || a.q.arrival - b.q.arrival || (a.q.rq < b.q.rq ? -1 : 1));
    const Q = pending.slice(0, MAX_NEW_REQUESTS);

    // chosenRoutes: phương án đã chọn cho từng xe (null = giữ nguyên). accepted: các khách được nhận. reloc: lần chuyển
    // khách G2 được chọn (nếu có).
    let chosenRoutes = V.map(() => null);
    const accepted = [];
    let reloc = null;

    // Chỉ sinh phương án và chọn kế hoạch khi có khách mới hoặc đang bật sắp xếp lại.
    if (Q.length || reoptOn) {
      if (Q.length) diag.genDecisions++;

      // Chỉ tính slack khi có giới hạn số phương án giữ lại (slack dùng để xếp hạng lúc cắt bớt).
      const wantSlack = poolCap !== Infinity;

      // forced[nhánh][xe] = xe bị "ép" giữ nguyên lộ trình. Với nhánh có hạn giờ chặt (DLS, EO, SHF), xe có khách đã
      // hứa mà giờ trả dự kiến đã trễ hơn p0 + hạn mức thì không được nhận thêm hay đổi gì.
      const forced = arms.map(A => V.map(v => (A.code === 4 || A.code === 8 || A.code === 13) && v.route.some(s => s.kind === DROP && R[s.r].hasPromise && eDr[s.r] > R[s.r].p0 + (A.code === 8 ? brOf(A, R[s.r]) : A.code === 13 ? R[s.r].bSH : A.B))));

      // Phương án "giữ nguyên lộ trình" của từng xe (mask = -1: mọi nhánh đều nhận).
      const NOOP = V.map(v => ({ uid: -1 - v.vi, vi: v.vi, noop: true, route: v.route, add: [], rep: null, cost: keepCost[v.vi], mask: -1 }));
      const pools = [];

      // expandRoot: từ một lộ trình gốc của xe v, sinh các phương án chèn khách: từng khách một (đơn), rồi chèn khách
      // thứ hai vào phương án đơn của khách thứ nhất (đôi, nếu allowPairs). Kết quả đẩy vào out.
      const expandRoot = (v, root, st, out, seen, allowPairs) => {
        // mk: chấm một lộ trình ứng viên bằng evalCand. Bỏ nếu trùng (seen) hoặc vi phạm ràng buộc cứng; không thì tạo
        // phương án { route, add (khách nhận thêm), cost, slack, mask (nhánh nào nhận) }.
        const mk = (route, add) => {
          if (seen) { const fp = fpOf(route); if (seen.has(fp)) return null; seen.add(fp); }
          const end = evalCand(v, route, st, snap, wantSlack);
          if (end < 0) return null;
          const c = { uid: uidCounter++, vi: v.vi, route, add, rep: root.rep, cost: end - tEval, slack: EV.slack, mask: gateMask() };
          out.push(c);
          if (root.rep && add.length === 0) { diag.rootOnly++; if (EV.lockOk) diag.rootOnlyLockOk++; if (c.cost < keepCost[v.vi]) { diag.rootOnlyCheaper++; if (EV.lockOk) diag.rootOnlyCheaperLockOk++; } }
          return c;
        };
        if (root.rep) mk(root.route, []);
        const singles = Q.map(q => {
          const ok = [];
          for (const route of insertionsOf(root.route, q.q.stopP, q.q.stopD)) { const c = mk(route, [q.i]); if (c) ok.push(c); }
          return ok;
        });
        if (Q.length === 2 && allowPairs) {
          for (const c1 of singles[0]) for (const route of insertionsOf(c1.route, Q[1].q.stopP, Q[1].q.stopD)) mk(route, [Q[0].i, Q[1].i].sort((a, b) => a - b));
        }
      };
      for (const v of V) {
        // Với mỗi xe: sinh phương án từ lộ trình hiện tại và từ các gốc sắp xếp lại; đếm khối lượng việc (chẩn đoán);
        // nếu quá poolCap thì giữ bớt bằng retainPortfolio.
        const st = starts[v.vi];
        const n = v.route.length;
        if (n > diag.maxSuffix) diag.maxSuffix = n;
        const roots = reoptOn ? reoptRoots(v) : [];
        diag.roots += roots.length;
        diag.vehDecisions++;
        let work = Q.length ? treeSize(n, Q.length) : 0;
        if (work > MAX_WORK_UNITS) diag.workCapHitsBase++;
        for (const rt of roots) work += treeSize(rt.route.length, Q.length);
        if (work > MAX_WORK_UNITS) diag.workCapHits++;
        const pool = [];
        const seen = roots.length ? new Set() : null;
        if (seen) seen.add(fpOf(v.route));
        expandRoot(v, { route: v.route, rep: null }, st, pool, seen, true);
        for (const rt of roots) expandRoot(v, rt, st, pool, seen, ro.rootPairs);
        diag.candidates += pool.length;
        if (pool.length > diag.maxPool) diag.maxPool = pool.length;
        if (pool.length + 1 > 100) diag.poolOver100++;
        let kept = pool;
        if (pool.length + 1 > poolCap) { diag.poolCapHits++; kept = retainPortfolio(v, pool, st, snap, tEval); }
        pools.push(kept);
      }

      // G2: chuyển một khách đang chờ w từ xe a sang xe b. Với mỗi (a, w) đủ điều kiện: aC = phương án của xe a sau khi
      // bỏ w (phải có ít nhất phương án không nhận thêm khách), bC = các phương án chèn w vào xe b (chỉ g2Targets xe
      // gần điểm đón nhất).
      const relocs = [];
      if (ro.g2 > 0) {
        for (const a of V) {
          const elig = [];
          a.route.forEach((s, idx) => { if (s.kind === PICK) { const r = R[s.r]; if ((r.state === ST_ACCEPTED || r.state === ST_WAITING) && r.veh === a.vi) elig.push({ ri: s.r, idx }); } });
          elig.sort((x, y) => x.idx - y.idx || (R[x.ri].q.rq < R[y.ri].q.rq ? -1 : 1));
          for (const { ri } of elig.slice(0, ro.g2)) {
            const q = R[ri].q;
            const rootA = { route: a.route.filter(s => s.r !== ri), rep: { type: 'G2from', ri } };
            const aC = [];
            expandRoot(a, rootA, starts[a.vi], aC, null, ro.rootPairs);
            if (!aC.length || aC[0].add.length !== 0) continue;
            let targets = V.filter(b => b !== a);
            if (targets.length > ro.g2Targets) {
              const sn = starts.map(s => s.node);
              targets = targets.slice().sort((x, y) => (snap[sn[x.vi] * N + q.o] - snap[sn[y.vi] * N + q.o]) || (x.idStr < y.idStr ? -1 : 1)).slice(0, ro.g2Targets);
            }
            const bC = new Map();
            for (const b of targets) {
              const list = [];
              for (const route of insertionsOf(b.route, q.stopP, q.stopD)) {
                const end = evalCand(b, route, starts[b.vi], snap, false);
                if (end < 0) continue;
                list.push({ uid: uidCounter++, vi: b.vi, route, add: [], rep: { type: 'G2to', ri }, cost: end - tEval, slack: null, mask: gateMask() });
              }
              if (list.length) bC.set(b.vi, list);
            }
            diag.candidates += aC.length;
            for (const l of bC.values()) diag.candidates += l.length;
            if (bC.size) relocs.push({ w: ri, a: a.vi, aC, bC });
          }
        }
      }

      // ===== CHỌN KẾ HOẠCH CHO TỪNG NHÁNH (nhận nhiều khách nhất, rồi chi phí nhỏ nhất, hòa thì theo mã) =====

      // addBest: giữ theo từng khóa các phương án rẻ nhất (cùng chi phí thì giữ cả danh sách để phân xử hòa sau).
      const addBest = (obj, key, c) => {
        const cur = obj[key];
        if (!cur || c.cost < cur.cost) obj[key] = { cost: c.cost, list: [c] };
        else if (c.cost === cur.cost) cur.list.push(c);
      };
      const idCache = new Map();

      // Mã phương án (nhớ lại để khỏi tính lại); phương án giữ nguyên có mã riêng.
      const idOfCand = c => {
        if (c.noop) { if (!idCache.has(c.uid)) idCache.set(c.uid, candId(c.vi, V[c.vi].route, true, [], tEval)); return idCache.get(c.uid); }
        if (!c.id) c.id = candId(c.vi, c.route, false, c.add, tEval);
        return c.id;
      };

      // pickFrom: trong các phương án hòa nhau của một mục, chọn một. Khi bật sắp xếp lại thì ưu tiên phương án không
      // sắp xếp lại; sau đó lấy mã nhỏ nhất (hoặc phần tử đầu nếu tieMode = "index").
      const pickFrom = entry => {
        if (entry.pick) return entry.pick;
        let list = entry.list;
        if (list.length > 1 && preferKeep && reoptOn) { const plain = list.filter(c => c.rep === null); if (plain.length) list = plain; }
        if (list.length === 1 || opts.tieMode === 'index') return (entry.pick = list[0]);
        let best = null;
        for (const c of list) if (best === null || idOfCand(c) < idOfCand(best)) best = c;
        return (entry.pick = best);
      };

      // selectPlan(ai): chọn kế hoạch cho cả đội theo nhánh thứ ai: nhận nhiều khách nhất, rồi tổng chi phí nhỏ nhất.
      // Thay cho bộ giải OR-Tools bằng cách liệt kê (chỉ có tối đa 2 khách mới): một xe nhận 1 hoặc cả 2 khách, hoặc
      // hai xe mỗi xe nhận một khách, có thể kèm một lần chuyển khách G2. countTies = có đếm số lần hòa vào diag hay
      // không.
      const selectPlan = (ai, countTies) => {
        const bit = 1 << ai;
        const fz = forced[ai];

        // bl[xe][khóa] = phương án rẻ nhất của xe cho từng nhóm khách nhận ("-" giữ nguyên, "0", "1", "01"), chỉ tính
        // các phương án mà nhánh này nhận (mask). Xe bị ép chỉ có phương án giữ nguyên.
        const bl = V.map(v => {
          const o = { '-': { cost: keepCost[v.vi], list: [NOOP[v.vi]] } };
          if (fz[v.vi]) return o;
          for (const c of pools[v.vi]) if (c.mask & bit) addBest(o, keyOfAdd(c.add, Q), c);
          return o;
        });

        // base = tổng chi phí khi mọi xe giữ nguyên. Chi phí một kế hoạch = base cộng chênh lệch của các xe thay đổi.
        let base = 0;
        for (const v of V) base += bl[v.vi]['-'].cost;
        let bestCount = 0, bestCost = base, ties = [{ items: [] }];

        // consider: so một kế hoạch với kế hoạch tốt nhất hiện có (nhiều khách hơn, hoặc bằng khách mà rẻ hơn). Bằng
        // hết thì giữ vào danh sách hòa (ties).
        const consider = (count, cost, plan) => {
          if (count > bestCount || (count === bestCount && cost < bestCost)) { bestCount = count; bestCost = cost; ties = [plan]; }
          else if (count === bestCount && cost === bestCost) ties.push(plan);
        };

        // Các nhóm khách một xe có thể nhận: "0" = khách thứ nhất, "1" = khách thứ hai, "01" = cả hai. sz(key) = số
        // khách của nhóm.
        const keys = Q.length === 2 ? ['0', '1', '01'] : Q.length === 1 ? ['0'] : [];
        const sz = k => (k === '-' ? 0 : k.length);

        // Trường hợp 1: một xe nhận 1 hoặc cả 2 khách, các xe khác giữ nguyên.
        for (const v of V) for (const key of keys) if (bl[v.vi][key]) consider(sz(key), base - bl[v.vi]['-'].cost + bl[v.vi][key].cost, { items: [[v.vi, bl[v.vi][key]]] });

        // Trường hợp 2: hai xe khác nhau, mỗi xe nhận một trong hai khách.
        if (Q.length === 2) {
          for (const v of V) for (const w of V) {
            if (v === w || !bl[v.vi]['0'] || !bl[w.vi]['1']) continue;
            consider(2, base - bl[v.vi]['-'].cost - bl[w.vi]['-'].cost + bl[v.vi]['0'].cost + bl[w.vi]['1'].cost, { items: [[v.vi, bl[v.vi]['0']], [w.vi, bl[w.vi]['1']]] });
          }
        }

        // Trường hợp 3: có một lần chuyển khách G2 (xe a bỏ khách w, xe b nhận w), cộng thêm các xe khác nhận khách
        // mới.
        for (const rl of relocs) {
          if (fz[rl.a]) continue;
          const aB = {};
          for (const c of rl.aC) if (c.mask & bit) addBest(aB, keyOfAdd(c.add, Q), c);
          if (!aB['-']) continue;
          for (const [bvi, list] of rl.bC) {
            if (fz[bvi]) continue;
            const bB = {};
            for (const c of list) if (c.mask & bit) addBest(bB, '-', c);
            if (!bB['-']) continue;
            for (const ka of ['-', ...keys]) {
              if (!aB[ka]) continue;
              const cnt = sz(ka);
              const cost0 = base - bl[rl.a]['-'].cost - bl[bvi]['-'].cost + aB[ka].cost + bB['-'].cost;
              const items0 = [[rl.a, aB[ka]], [bvi, bB['-']]];
              const rel = { w: rl.w, a: rl.a, b: bvi };
              consider(cnt, cost0, { items: items0, rel });
              const remKeys = ka === '-' ? keys : (ka === '0' && Q.length === 2) ? ['1'] : (ka === '1') ? ['0'] : [];
              for (const c of V) {
                if (c.vi === rl.a || c.vi === bvi) continue;
                for (const kc of remKeys) if (bl[c.vi][kc]) consider(cnt + sz(kc), cost0 - bl[c.vi]['-'].cost + bl[c.vi][kc].cost, { items: [...items0, [c.vi, bl[c.vi][kc]]], rel });
              }
              if (ka === '-' && Q.length === 2) {
                for (const c of V) for (const d of V) {
                  if (c === d || c.vi === rl.a || c.vi === bvi || d.vi === rl.a || d.vi === bvi || !bl[c.vi]['0'] || !bl[d.vi]['1']) continue;
                  consider(cnt + 2, cost0 - bl[c.vi]['-'].cost - bl[d.vi]['-'].cost + bl[c.vi]['0'].cost + bl[d.vi]['1'].cost, { items: [...items0, [c.vi, bl[c.vi]['0']], [d.vi, bl[d.vi]['1']]], rel });
                }
              }
            }
          }
        }
        if (countTies && ties.length > 1) diag.tieDecisions++;

        // vecOf: đổi một kế hoạch thành phương án cụ thể của từng xe (xe không có trong kế hoạch thì giữ nguyên).
        const vecOf = plan => {
          const ch = V.map(v => null);
          for (const [vi, entry] of plan.items) ch[vi] = pickFrom(entry);
          for (const v of V) if (!ch[v.vi]) ch[v.vi] = pickFrom(bl[v.vi]['-']);
          return ch;
        };

        // Nhiều kế hoạch hòa nhau thì phân xử: ưu tiên ít sắp xếp lại (nếu bật); rồi so mã phương án theo thứ tự mã xe
        // - ở xe đầu tiên có hai mã khác nhau, bên mã nhỏ hơn thắng (giống C#).
        let winner = ties[0], wv = vecOf(ties[0]);
        if (ties.length > 1) {
          diag.tieBreaksByIdentity++;
          const score = ch => ch.reduce((a, c) => a + (c.rep ? 1 : 0), 0);
          for (let k = 1; k < ties.length; k++) {
            const cv = vecOf(ties[k]);
            if (preferKeep && reoptOn) { const sa = score(cv), sb = score(wv); if (sa !== sb) { if (sa < sb) { winner = ties[k]; wv = cv; } continue; } }
            if (opts.tieMode === 'index') continue;
            for (const v of vehOrder) {
              const a = cv[v.vi], b = wv[v.vi];
              if (a === b) continue;
              const ia = idOfCand(a), ib = idOfCand(b);
              if (ia === ib) continue;
              if (ia < ib) { winner = ties[k]; wv = cv; }
              break;
            }
          }
        }
        return { ch: wv, rel: winner.rel || null, count: bestCount, key: wv.map(c => c.uid).join(',') };
      };

      // Chọn kế hoạch cho mọi nhánh trên cùng tập phương án. plan = kế hoạch của nhánh quyết định thật (nhánh 0); các
      // nhánh bóng chỉ để so sánh.
      const sel = arms.map((A, ai) => selectPlan(ai, ai === 0));
      const plan = sel[0];

      // Đếm khác biệt giữa các cặp nhánh trên cùng trạng thái: pruneDiff = hai nhánh lọc khác nhau ít nhất một phương
      // án; selDiff = chọn kế hoạch khác nhau; acceptDiff = nhận số khách khác nhau.
      if (pairs.length) {
        let any = false;
        for (const p of pools) if (p.length) { any = true; break; }
        if (any || relocs.length) {
          for (const pr of pairs) {
            pr.decisions++;
            const bi = 1 << pr.i, bj = 1 << pr.j;
            let diff = false;
            for (const p of pools) { for (const c of p) if (((c.mask & bi) === 0) !== ((c.mask & bj) === 0)) { diff = true; break; } if (diff) break; }
            if (!diff) for (const rl of relocs) {
              for (const c of rl.aC) if (((c.mask & bi) === 0) !== ((c.mask & bj) === 0)) { diff = true; break; }
              if (!diff) for (const l of rl.bC.values()) { for (const c of l) if (((c.mask & bi) === 0) !== ((c.mask & bj) === 0)) { diff = true; break; } if (diff) break; }
              if (diff) break;
            }
            if (diff) pr.pruneDiff++;
            if (sel[pr.i].key !== sel[pr.j].key) pr.selDiff++;
            if (sel[pr.i].count !== sel[pr.j].count) pr.acceptDiff++;
          }
        }
      }

      // Đếm số lần mỗi nhánh bóng chọn khác, hoặc nhận số khách khác, nhánh quyết định thật.
      for (let ai = 1; ai < arms.length; ai++) {
        if (sel[ai].key !== plan.key) shadowDiff[arms[ai].key] = (shadowDiff[arms[ai].key] || 0) + 1;
        if (sel[ai].count !== plan.count) shadowAcceptDiff[arms[ai].key] = (shadowAcceptDiff[arms[ai].key] || 0) + 1;
      }
      if (forced[0].some(x => x)) diag.forcedVehicleDecisions += forced[0].filter(x => x).length;

      // ===== ÁP KẾ HOẠCH CỦA NHÁNH QUYẾT ĐỊNH THẬT =====

      // Ghi lại phương án của từng xe, danh sách khách được nhận, các lần sắp xếp lại được chọn và lần chuyển khách G2
      // (reloc).
      chosenRoutes = plan.ch.map(c => (c.noop ? null : c));
      for (const c of plan.ch) if (!c.noop) for (const ri of c.add) accepted.push(ri);
      for (const c of plan.ch) if (!c.noop && c.rep) { diag.reoptChosen++; if (c.rep.type === 'G1') diag.reoptChosenG1++; if (c.rep.type === 'DR') diag.reoptChosenDR++; }
      reloc = plan.rel;

      // Ghi nhật ký quyết định (khi bật trace).
      if (trace) trace.push({ t: tEval, before: V.map(v => v.route.map(s => (s.kind === PICK ? 'P' : 'D') + ':' + R[s.r].q.rq)), onboard: V.map(v => v.onboard.map(ri => R[ri].q.rq)), Q: Q.map(q => q.q.rq), chosen: plan.ch.map(c => (c.noop ? null : { add: c.add.map(ri => R[ri].q.rq), rep: c.rep ? { type: c.rep.type, rq: R[c.rep.ri].q.rq } : null, route: c.route.map(s => (s.kind === PICK ? 'P' : 'D') + ':' + R[s.r].q.rq) })), rel: reloc ? { rq: R[reloc.w].q.rq, from: V[reloc.a].id, to: V[reloc.b].id } : null, keys: Object.fromEntries(arms.map((A, ai) => [A.key, sel[ai].key])) });

      // Kết quả của khách mới: được chọn thì nhận; có phương án khả thi nhưng không được chọn thì hoãn (deferred);
      // không có phương án nào khả thi thì từ chối (giống C#).
      const feasible = Q.map(() => false);
      const markFeasible = c => { if (!(c.mask & 1)) return; for (const ri of c.add) { const qi = Q.findIndex(q => q.i === ri); if (qi >= 0) feasible[qi] = true; } };
      for (let vi = 0; vi < V.length; vi++) if (!forced[0][vi]) for (const c of pools[vi]) markFeasible(c);
      for (const rl of relocs) if (!forced[0][rl.a]) { let okB = false; for (const [bvi, l] of rl.bC) if (!forced[0][bvi] && l.some(c => c.mask & 1)) okB = true; if (okB && rl.aC.some(c => c.add.length === 0 && (c.mask & 1))) for (const c of rl.aC) markFeasible(c); }
      Q.forEach((q, qi) => {
        if (accepted.includes(q.i)) return;
        if (feasible[qi]) { diag.deferred++; return; }
        q.state = ST_REJECTED;
      });
    }

    // Ghi kế hoạch vào xe (đổi lộ trình, tăng phiên bản kế hoạch), gán xe cho khách vừa nhận và đổi xe cho khách bị G2
    // chuyển.
    for (const v of V) { const ch = chosenRoutes[v.vi]; if (ch) { v.route = ch.route.slice(); v.planVersion += 1; } }
    for (const ri of accepted) { R[ri].state = ST_ACCEPTED; R[ri].veh = chosenRoutes.findIndex(c => c && c.add.includes(ri)); }
    if (reloc) { R[reloc.w].veh = reloc.b; R[reloc.w].switches++; diag.relocations++; }

    // Công bố lại giờ cho các khách đã được hứa: chiếu lại lộ trình mới (pPk, pDr). Nếu giờ đón hoặc trả khác giờ đã
    // công bố thì ghi một lần đổi giờ vào hồ sơ khách, với ba loại chênh lệch: c = p - e do quyết định (đưa vào sổ hạn
    // mức), z = p - pubP là cái khách nhìn thấy, x = e - pubP do ngoại cảnh (giữ nguyên lộ trình thì giờ cũng đã đổi).
    for (const v of V) {
      project(v, v.route, starts[v.vi], snap);
      for (const s of v.route) { if (s.kind === PICK) pPk[s.r] = tmpPk[s.r]; else pDr[s.r] = tmpDr[s.r]; }
      for (const ri of v.onboard) pPk[ri] = R[ri].pickup;
      const riders = new Set();
      for (const s of v.route) riders.add(s.r);
      for (const ri of riders) {
        const r = R[ri];
        if (!r.hasPromise) continue;
        const e = eDr[ri], p = pDr[ri], ek = ePk[ri], pk = pPk[ri];
        if (e === r.pubP && p === e && ek === r.pubPk && pk === ek) continue;
        let pkShown = pk;
        if (r.state !== ST_ONBOARD && pk > r.q.latest) { fcCount.quoteBeyondRevision++; if (clipPk) { pkShown = r.q.latest; fcCount.clippedRevision++; } }
        const c = p - e, z = p - r.pubP, x = e - r.pubP;
        r.revCount++;
        if (c !== 0) { r.k++; r.S += Math.abs(c); if (Math.abs(c) > r.M) r.M = Math.abs(c); r.cs.push(c); }
        charge(r, c);
        r.revs.push([tEval, x, c, z, e - r.p0, pk - r.pubPk, pk - ek, p, e, pkShown, ek]);
        if (z !== 0) r.zs.push(z);
        if (z > r.maxPost) r.maxPost = z;
        if (isMaterial(r.pubPkShown, pkShown, r.pubP, p)) r.notif++;
        r.pubP = p; r.pubPk = pk; r.pubPkShown = pkShown;
      }
    }

    // Khách được nhận ở vòng trước: công bố lời hứa đầu tiên (giờ trả hứa p0, giờ đón hứa pk0) và tính độ dư slk = pk0
    // + thời gian ngồi xe tối đa - p0 (nhánh kiểu Elmi dùng để chia hạn mức).
    for (const ri of toOpen) {
      const r = R[ri];
      r.hasPromise = true; r.t0 = tEval; r.p0 = pDr[ri]; r.pk0 = pPk[ri]; r.pubP = r.p0; r.pubPk = r.pk0;
      r.slk = Math.max(0, r.pk0 + r.q.maxRide - r.p0);
      r.pk0Shown = r.pk0;
      if (r.pk0 > r.q.latest) { fcCount.quoteBeyondInitial++; if (clipPk) { r.pk0Shown = r.q.latest; fcCount.clippedInitial++; } }
      r.pubPkShown = r.pk0Shown;
    }

    // ===== ĐIỂM CHIA SẺ (SHADOW) =====

    // Chấm điểm chia sẻ cho các khách vừa được hứa (chỉ đọc trạng thái lộ trình, không đổi quyết định). Với mỗi khách:
    // dựng danh sách điểm dừng của xe (giờ T, độ dư h, số người), gọi SSC.score, lưu S, Sw (phần tính tới điểm đón), Sd
    // (phần sau đó) và n. Nếu có nhánh Shadow thì phân lớp khách và tính hạn mức bSH.
    if (SSC && toOpen.length) {
      const batchSet = new Set(toOpen);
      for (const ri of toOpen) {
        const r = R[ri], v = V[r.veh], st = starts[v.vi];

        // h = độ dư của điểm dừng. Điểm đón của khách đã hứa bị khóa nên h = 0. Điểm trả: khách chưa hứa hoặc vừa được
        // hứa ở lượt này lấy độ dư vật lý; khách đã hứa từ trước lấy không quá hạn mức còn lại (budgetForScore - Labs).
        const stops = v.route.map(s => {
          const j = R[s.r], T = s.kind === PICK ? pPk[s.r] : pDr[s.r];
          let h;
          if (s.kind === PICK) h = j.hasPromise ? 0 : Math.max(0, j.q.latest - T);
          else {
            const pt = j.state === ST_ONBOARD ? j.pickup : pPk[s.r];
            const phys = Math.max(0, pt + j.q.maxRide - T);
            h = (!j.hasPromise || batchSet.has(s.r)) ? phys : Math.min(phys, Math.max(0, budgetForScore(j) - j.Labs));
          }
          return { node: s.node, kind: s.kind, r: s.r, T, h, party: j.q.party || 1 };
        });
        const iP = v.route.indexOf(r.q.stopP), iD = v.route.indexOf(r.q.stopD);
        if (iP < 0 || iD < 0 || iD < iP) throw new Error('sscore: target stops not on route');

        // Phần cạnh xe đang chạy dở (nếu có), để bộ chấm điểm tích phân nốt như các chặng sau; null khi xe đang đứng ở
        // nút.
        const pos = v.pos;
        let arc = null;
        if (pos.from >= 0 && pos.phi > 0) { const pm = Math.floor(pos.phi * 1000 + 1e-9); if (pm < 1000) arc = { from: pos.from, pm: Math.max(pm, 1) }; }
        if (arc && pos.to !== st.node) throw new Error('sscore: arc end is not the vehicle start');

        // Số lần G2 đã chuyển khách này trước lời hứa đầu tiên.
        r.swP = r.switches;
        const res = SSC.score({ tEval, bin, start: st, arc, load0: v.load, cap: v.cap, stops, iP, iD, dwell, rq: r.q.rq, ri });
        r.sS = res.S; r.sSw = res.Sw; r.sSd = res.Sd; r.sInst = res.n;
        if (!Number.isFinite(r.sS)) throw new Error('sscore: non-finite score');
      }

      // Nhánh Shadow: phân lớp đóng băng cho khách (0 = được bảo đảm, 1 = được phép dời) và hạn mức bSH = làm tròn(lớp
      // x slk), tức lớp 0 có hạn mức 0, lớp 1 có cả slk.
      if (HAS_SH) for (const ri of toOpen) {
        const r = R[ri];
        r.aSH = SSC.classOf(r);
        if (r.aSH !== 0 && r.aSH !== 1) throw new Error('sscore: classOf must return 0 or 1');
        r.bSH = Math.round(r.aSH * r.slk);
      }
    }
    return accepted;
  }

  // Một lần đổi giờ có "đáng kể" (đáng báo cho khách) không? Có khi giờ đón hoặc giờ trả lệch từ 1 giây trở lên, hoặc
  // nhảy sang phút khác (luật MaterialRevisionRule của C#).
  function isMaterial(oPk, nPk, oDr, nDr) {
    return Math.abs(nPk - oPk) >= 1000 || Math.abs(nDr - oDr) >= 1000
      || Math.floor(oPk / 60000) !== Math.floor(nPk / 60000) || Math.floor(oDr / 60000) !== Math.floor(nDr / 60000);
  }

  // Một lượt điều phối tại thời điểm t: gọi decide lặp lại (vi bước) cho tới khi không còn khách mới được nhận. Khách
  // nhận ở vòng trước được mở lời hứa ở vòng sau. maxMicrosteps chặn vòng lặp vô hạn.
  function batch(t) {
    let toOpen = [];
    const maxMicro = opts.maxMicrosteps || 1000;
    for (let micro = 0; micro < maxMicro; micro++) {
      if (micro > 0) diag.microsteps++;
      const acc = decide(t, toOpen);
      if (!acc.length) break;
      for (const ri of acc) R[ri].state = ST_WAITING;
      toOpen = acc;
      if (micro === maxMicro - 1) throw new Error('microsteps did not converge');
    }
  }

  // ===== VÒNG LẶP SỰ KIỆN =====

  // Nhảy từ mốc này sang mốc kế tiếp, là mốc nhỏ nhất trong: xe tới điểm dừng hoặc hết dừng, hết khung giờ (đổi hệ số
  // kẹt xe), khách mới đến, hoặc (khi hết khách đến) hết drainTimerMs. Cho mọi xe chạy tới mốc rồi điều phối (batch).
  // Dừng khi hết khách, hết việc và mọi xe đã rảnh. Quá wallBudgetMs thời gian thật thì báo lỗi WALL_BUDGET.
  let t = 0, ai = 0;
  let nActive = 0;
  const wallEnd = opts.wallBudgetMs ? Date.now() + opts.wallBudgetMs : 0;
  batch(0);
  for (let guard = 0; guard < 5000000; guard++) {
    if (wallEnd && Date.now() > wallEnd) { const err = new Error(`wall budget ${opts.wallBudgetMs} ms exceeded at sim time ${t} ms`); err.code = 'WALL_BUDGET'; throw err; }
    const nextArrival = ai < nR ? reqs[ai].arrival : null;
    let active = false;
    for (let k = nActive; k < nR; k++) { const s = R[k].state; if (s === ST_PENDING || s === ST_ACCEPTED || s === ST_WAITING || s === ST_ONBOARD) { active = true; nActive = k; break; } }
    if (!active) nActive = nR;
    const physical = V.some(v => v.route.length || v.load || v.busyUntil > t);
    if (nextArrival === null && !active && !physical) break;
    let tn = Infinity;
    for (const v of V) { const d = timeToNextBoundary(v, t); if (t + d < tn) tn = t + d; }
    const binStart = (Math.floor(t / BIN + 1e-12) + 1) * BIN;
    if (binStart < tn) tn = binStart;
    if (nextArrival !== null && nextArrival < tn) tn = nextArrival;
    if (nextArrival === null && t + P.drainTimerMs < tn) tn = t + P.drainTimerMs;
    for (const v of V) advance(v, t, tn);
    t = tn;
    while (ai < nR && reqs[ai].arrival <= t + 1e-6) ai++;
    batch(t);
    if (t > P.clockGuardMs) throw new Error('runaway clock');
  }

  // ===== KẾT QUẢ =====

  // Bảng các khách đã được hứa: giờ hứa, giờ đón và trả thật, các lần đổi giờ, sổ dời giờ (kèm điểm chia sẻ nếu có).
  const riders = R.filter(r => r.hasPromise).map(r => ({
    rq: r.q.rq, arrival: r.q.arrival, latest: r.q.latest, maxRide: r.q.maxRide, direct: r.q.direct,
    t0: r.t0, p0: r.p0, pk0: r.pk0, pk0Shown: r.pk0Shown, A: r.A, pickup: r.pickup, served: r.state === ST_DONE, veh: r.veh,
    S: r.S, k: r.k, M: r.M, net: r.net, zs: r.zs, notif: r.notif, maxPost: r.maxPost, cs: r.cs, revs: r.revs, revCount: r.revCount,
    latePickup: r.latePickup, switches: r.switches, slk: r.slk, Labs: r.Labs,
    ...(SSC ? { sS: r.sS, sSw: r.sSw, sSd: r.sSd, sInst: r.sInst, aSH: r.aSH, bSH: r.bSH, swP: r.swP } : {}),
  }));

  // shared = khách có thời gian ngồi xe chồng lên một khách khác trên cùng xe (đi chung).
  const byVeh = new Map();
  for (const r of riders) if (r.served) { if (!byVeh.has(r.veh)) byVeh.set(r.veh, []); byVeh.get(r.veh).push(r); }
  for (const r of riders) r.shared = !!(r.served && byVeh.get(r.veh).some(o => o !== r && o.pickup < r.A && r.pickup < o.A));

  // Tổng thời gian cả đội chạy (moveMs) và chạy có khách (loadedMoveMs).
  const fleet = { moveMs: V.reduce((a, v) => a + v.moveMs, 0), loadedMoveMs: V.reduce((a, v) => a + v.loadedMoveMs, 0) };

  // Trả về: khách, số khách bị từ chối, bộ đếm chẩn đoán, khác biệt của nhánh bóng và của các cặp nhánh, nhật ký.
  return {
    riders, rejected: R.filter(r => r.state === ST_REJECTED).length, requests: nR, diag, fleet,
    shadowDiff, shadowAcceptDiff, pairs: pairs.map(({ key, decisions, pruneDiff, selDiff, acceptDiff }) => ({ key, decisions, pruneDiff, selDiff, acceptDiff })),
    arms: arms.map(a => a.key), trace, fcCount,
  };
}

// Xuất ra simulate và các hàm phụ (tên nhánh, luật nhận phương án, ghi sổ...) cho script khác và test dùng.
module.exports = { simulate, armKey, parseArm, treeSize, admits, charge, armOf, ST: { ST_PENDING, ST_ACCEPTED, ST_WAITING, ST_ONBOARD, ST_DONE, ST_REJECTED } };
