// MÔ PHỎNG BƯỚC "CHUẨN HÓA" CỦA RIDEBOUND (FleetPyManhattanNormalizer.cs) cho phần thay đổi theo tham số.
// maxRideFromPermille tính thời gian ngồi xe tối đa = max(thời gian đi thẳng, thời gian đi thẳng x permille / 1000),
// làm tròn về số chẵn khi hòa, giống C#. Các phần khác của kịch bản (khách, mã yêu cầu, tập nút, cung đường) không phụ
// thuộc ScenarioId, số xe hay permille.
'use strict';

// decimal.Round(value * numerator / denominator, 0, MidpointRounding.ToEven) for non-negative integers
function scaleTiesToEven(value, numerator, denominator) {
  const n = BigInt(value) * BigInt(numerator);
  const d = BigInt(denominator);
  let q = n / d;
  const r2 = (n % d) * 2n;
  if (r2 > d || (r2 === d && q % 2n === 1n)) q += 1n;
  return Number(q);
}

function maxRideFromPermille(direct, permille) {
  return Math.max(direct, scaleTiesToEven(direct, permille, 1000));
}

module.exports = { maxRideFromPermille };
