// ĐƯỜNG DẪN DỮ LIỆU CỦA BỘ MÔ PHỎNG NHANH.
// Mọi script của src/fastsim lấy thư mục dữ liệu gốc từ đây: DATA = biến môi trường RB_DATA (bắt buộc phải đặt, đổi \
// thành /). Cấu trúc thư mục dữ liệu xem src/fastsim/README.md.
'use strict';
const path = require('path');
if (!process.env.RB_DATA) throw new Error('RB_DATA is not set: the data root of the fast simulator (see src/fastsim/README.md)');
module.exports = { DATA: path.resolve(process.env.RB_DATA).replace(/\\/g, '/') };
