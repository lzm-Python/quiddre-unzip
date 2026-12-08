// Quiddre Unzip Web — ZIP 解析内核
// 零依赖：自己实现 INFLATE，只按需读取文件片段，不把整个压缩包读进内存。

/* ---------------- 字节工具 ---------------- */

const dec = new TextDecoder('utf-8', { fatal: true });
const decLoose = new TextDecoder('utf-8');
let decGbk = null;
try { decGbk = new TextDecoder('gbk'); } catch (e) { decGbk = null; }

function u16(b, o) { return b[o] | (b[o + 1] << 8); }
function u32(b, o) { return (b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24)) >>> 0; }
function u64(b, o) { return u32(b, o) + u32(b, o + 4) * 4294967296; }

// 文件名解码：先按严格 UTF-8 解，失败退回 GBK（国内打的包大多是 GBK）
function decodeName(bytes) {
  try { return dec.decode(bytes); } catch (e) { }
  if (decGbk) {
    try { return decGbk.decode(bytes); } catch (e) { }
  }
  return decLoose.decode(bytes);
}

/* ---------------- CRC32 ---------------- */

const CRC_TABLE = (() => {
  const t = new Uint32Array(256);
  for (let i = 0; i < 256; i++) {
    let c = i;
    for (let k = 0; k < 8; k++) c = c & 1 ? 0xEDB88320 ^ (c >>> 1) : c >>> 1;
    t[i] = c >>> 0;
  }
  return t;
})();

export function crc32(buf) {
  let c = 0xFFFFFFFF;
  for (let i = 0; i < buf.length; i++) c = CRC_TABLE[(c ^ buf[i]) & 0xFF] ^ (c >>> 8);
  return (c ^ 0xFFFFFFFF) >>> 0;
}

/* ---------------- INFLATE（RFC 1951） ---------------- */

const LBASE = [3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258];
const LEXTRA = [0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0];
const DBASE = [1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577];
const DEXTRA = [0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13];
const CLORDER = [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15];

class BitReader {
  constructor(data) { this.d = data; this.p = 0; this.buf = 0; this.cnt = 0; }
  bits(n) {
    let v = this.buf;
    while (this.cnt < n) {
      if (this.p >= this.d.length) throw new Error('数据被截断');
      v |= this.d[this.p++] << this.cnt;
      this.cnt += 8;
    }
    this.buf = v >>> n;
    this.cnt -= n;
    return v & ((1 << n) - 1);
  }
  align() { this.buf = 0; this.cnt = 0; }
}

function buildHuff(lengths) {
  const count = new Uint16Array(16);
  const symbol = new Uint16Array(lengths.length);
  for (let i = 0; i < lengths.length; i++) count[lengths[i]]++;
  count[0] = 0;
  const offs = new Uint16Array(16);
  for (let i = 1; i < 16; i++) offs[i] = offs[i - 1] + count[i - 1];
  for (let i = 0; i < lengths.length; i++) if (lengths[i]) symbol[offs[lengths[i]]++] = i;
  return { count, symbol };
}

function decodeSym(br, h) {
  let code = 0, first = 0, index = 0;
  for (let len = 1; len < 16; len++) {
    code |= br.bits(1);
    const c = h.count[len];
    if (code - c < first) return h.symbol[index + (code - first)];
    index += c;
    first = (first + c) << 1;
    code <<= 1;
  }
  throw new Error('无效的 Huffman 编码');
}

let FIXED_LIT = null, FIXED_DIST = null;
function fixedTables() {
  if (FIXED_LIT) return;
  const l = new Uint8Array(288);
  for (let i = 0; i < 144; i++) l[i] = 8;
  for (let i = 144; i < 256; i++) l[i] = 9;
  for (let i = 256; i < 280; i++) l[i] = 7;
  for (let i = 280; i < 288; i++) l[i] = 8;
  FIXED_LIT = buildHuff(l);
  const d = new Uint8Array(30).fill(5);
  FIXED_DIST = buildHuff(d);
}

export function inflateRaw(input) {
  const br = new BitReader(input);
  let out = new Uint8Array(Math.max(1024, input.length * 4));
  let op = 0;
  const need = n => {
    if (op + n <= out.length) return;
    let size = out.length;
    while (size < op + n) size *= 2;
    const nb = new Uint8Array(size);
    nb.set(out.subarray(0, op));
    out = nb;
  };

  let last = 0;
  while (!last) {
    last = br.bits(1);
    const type = br.bits(2);
    if (type === 0) {
      br.align();
      const len = br.bits(16);
      br.bits(16);
      need(len);
      for (let i = 0; i < len; i++) out[op++] = br.bits(8);
    } else if (type === 1 || type === 2) {
      let lit, dist;
      if (type === 1) { fixedTables(); lit = FIXED_LIT; dist = FIXED_DIST; }
      else {
        const hlit = br.bits(5) + 257, hdist = br.bits(5) + 1, hclen = br.bits(4) + 4;
        const cl = new Uint8Array(19);
        for (let i = 0; i < hclen; i++) cl[CLORDER[i]] = br.bits(3);
        const clh = buildHuff(cl);
        const lens = new Uint8Array(hlit + hdist);
        let i = 0;
        while (i < lens.length) {
          const sym = decodeSym(br, clh);
          if (sym < 16) lens[i++] = sym;
          else if (sym === 16) {
            if (i === 0) throw new Error('重复码缺少前值');
            const prev = lens[i - 1], n = 3 + br.bits(2);
            for (let k = 0; k < n; k++) lens[i++] = prev;
          } else if (sym === 17) {
            const n = 3 + br.bits(3);
            for (let k = 0; k < n; k++) lens[i++] = 0;
          } else {
            const n = 11 + br.bits(7);
            for (let k = 0; k < n; k++) lens[i++] = 0;
          }
        }
        lit = buildHuff(lens.subarray(0, hlit));
        dist = buildHuff(lens.subarray(hlit));
      }
      for (;;) {
        const sym = decodeSym(br, lit);
        if (sym < 256) { need(1); out[op++] = sym; }
        else if (sym === 256) break;
        else {
          const li = sym - 257;
          if (li >= 29) throw new Error('无效的长度码');
          const len = LBASE[li] + (LEXTRA[li] ? br.bits(LEXTRA[li]) : 0);
          const di = decodeSym(br, dist);
          if (di >= 30) throw new Error('无效的距离码');
          const back = DBASE[di] + (DEXTRA[di] ? br.bits(DEXTRA[di]) : 0);
          if (back > op) throw new Error('距离超出已解压数据');
          need(len);
          let from = op - back;
          for (let k = 0; k < len; k++) out[op++] = out[from++];
        }
      }
    } else {
      throw new Error('不支持的块类型');
    }
  }
  return out.subarray(0, op);
}

/* ---------------- ZIP 结构 ---------------- */

const SIG_EOCD = 0x06054b50;
const SIG_EOCD64 = 0x06064b50;
const SIG_LOC64 = 0x07064b50;
const SIG_CEN = 0x02014b50;
const SIG_LOC = 0x04034b50;

export class ZipArchive {
  // read(start, end) -> Promise<Uint8Array>
  constructor(size, read) {
    this.size = size;
    this._read = read;
    this.entries = [];
    this.comment = '';
    this.encryptedCount = 0;
  }

  async open() {
    if (this.size < 22) throw new Error('文件太小，不是 ZIP');
    const tailLen = Math.min(this.size, 66560);
    const tail = await this._read(this.size - tailLen, this.size);

    let eocd = -1;
    for (let i = tail.length - 22; i >= 0; i--) {
      if (u32(tail, i) === SIG_EOCD) { eocd = i; break; }
    }
    if (eocd < 0) throw new Error('找不到中央目录，可能不是 ZIP 或文件已损坏');

    let count = u16(tail, eocd + 10);
    let cdSize = u32(tail, eocd + 12);
    let cdOff = u32(tail, eocd + 16);
    const cmtLen = u16(tail, eocd + 20);
    if (cmtLen > 0) this.comment = decodeName(tail.subarray(eocd + 22, eocd + 22 + cmtLen));

    // ZIP64
    if (count === 0xFFFF || cdSize === 0xFFFFFFFF || cdOff === 0xFFFFFFFF) {
      const locPos = this.size - tailLen + eocd - 20;
      if (locPos >= 0) {
        const loc = await this._read(locPos, locPos + 20);
        if (u32(loc, 0) === SIG_LOC64) {
          const e64Off = u64(loc, 8);
          const e64 = await this._read(e64Off, e64Off + 56);
          if (u32(e64, 0) === SIG_EOCD64) {
            count = u64(e64, 32);
            cdSize = u64(e64, 40);
            cdOff = u64(e64, 48);
          }
        }
      }
    }

    const cd = await this._read(cdOff, cdOff + cdSize);
    let p = 0;
    for (let n = 0; n < count; n++) {
      if (p + 46 > cd.length || u32(cd, p) !== SIG_CEN) break;
      const flags = u16(cd, p + 8);
      const method = u16(cd, p + 10);
      const dosTime = u16(cd, p + 12);
      const dosDate = u16(cd, p + 14);
      const crc = u32(cd, p + 16);
      let csize = u32(cd, p + 20);
      let usize = u32(cd, p + 24);
      const nlen = u16(cd, p + 28);
      const elen = u16(cd, p + 30);
      const clen = u16(cd, p + 32);
      const eattr = u32(cd, p + 38);
      let lho = u32(cd, p + 42);

      const nameBytes = cd.subarray(p + 46, p + 46 + nlen);
      let name = decodeName(nameBytes);
      const extra = cd.subarray(p + 46 + nlen, p + 46 + nlen + elen);

      // 扩展字段：ZIP64 与 Unicode 路径
      let ep = 0;
      while (ep + 4 <= extra.length) {
        const tag = u16(extra, ep), sz = u16(extra, ep + 2);
        const body = extra.subarray(ep + 4, ep + 4 + sz);
        if (tag === 0x0001) {
          let q = 0;
          if (usize === 0xFFFFFFFF && q + 8 <= body.length) { usize = u64(body, q); q += 8; }
          if (csize === 0xFFFFFFFF && q + 8 <= body.length) { csize = u64(body, q); q += 8; }
          if (lho === 0xFFFFFFFF && q + 8 <= body.length) { lho = u64(body, q); q += 8; }
        } else if (tag === 0x7075 && body.length > 5 && body[0] === 1) {
          const alt = decodeName(body.subarray(5));
          if (alt) name = alt;
        }
        ep += 4 + sz;
      }

      const isDir = name.endsWith('/') || (eattr & 0x10) !== 0;
      const encrypted = (flags & 1) !== 0;
      if (encrypted) this.encryptedCount++;

      this.entries.push({
        name, isDir, encrypted,
        method, crc, compressedSize: csize, size: usize,
        offset: lho, flags,
        time: dosToDate(dosDate, dosTime)
      });
      p += 46 + nlen + elen + clen;
    }

    if (!this.entries.length) throw new Error('包里没有文件');
    return this;
  }

  // 读出某个条目的原始字节
  async read(entry, onProgress) {
    if (entry.isDir) return new Uint8Array(0);
    if (entry.encrypted) throw new Error('这个文件加了密码，网页版暂不处理');

    const head = await this._read(entry.offset, entry.offset + 30);
    if (u32(head, 0) !== SIG_LOC) throw new Error('本地文件头损坏：' + entry.name);
    const nlen = u16(head, 26), elen = u16(head, 28);
    const start = entry.offset + 30 + nlen + elen;

    let raw;
    const CHUNK = 8 * 1024 * 1024;
    if (entry.compressedSize <= CHUNK) {
      raw = await this._read(start, start + entry.compressedSize);
    } else {
      raw = new Uint8Array(entry.compressedSize);
      let done = 0;
      while (done < entry.compressedSize) {
        const end = Math.min(done + CHUNK, entry.compressedSize);
        const part = await this._read(start + done, start + end);
        raw.set(part, done);
        done = end;
        if (onProgress) onProgress(done / entry.compressedSize);
      }
    }

    if (entry.method === 0) return raw;
    if (entry.method === 8) {
      const out = inflateRaw(raw);
      if (entry.size !== 0xFFFFFFFF && out.length !== entry.size) {
        // 尺寸不符但内容可能仍可用，交给 CRC 兜底
      }
      return out;
    }
    if (entry.method === 12) throw new Error('BZIP2 压缩，网页版不支持');
    if (entry.method === 14) throw new Error('LZMA 压缩，网页版不支持');
    if (entry.method === 93) throw new Error('ZSTD 压缩，网页版不支持');
    throw new Error('未知压缩方式 ' + entry.method);
  }

  // 校验 CRC
  verify(entry, data) {
    if (entry.crc === 0) return true;
    return crc32(data) === entry.crc;
  }
}

function dosToDate(d, t) {
  const year = 1980 + ((d >> 9) & 0x7F);
  const month = ((d >> 5) & 0x0F) - 1;
  const day = d & 0x1F;
  const hh = (t >> 11) & 0x1F, mm = (t >> 5) & 0x3F, ss = (t & 0x1F) * 2;
  const dt = new Date(year, month, day, hh, mm, ss);
  return isNaN(dt.getTime()) ? null : dt;
}

/* ---------------- 简易 ZIP 打包（仅 STORE，用于“打包下载”） ---------------- */

export function buildZip(files) {
  // files: [{name, data:Uint8Array}]
  const enc = new TextEncoder();
  const chunks = [];
  const central = [];
  let offset = 0;

  for (const f of files) {
    const nameBytes = enc.encode(f.name);
    const crc = crc32(f.data);
    const len = f.data.length;
    const lh = new Uint8Array(30 + nameBytes.length);
    const dv = new DataView(lh.buffer);
    dv.setUint32(0, SIG_LOC, true);
    dv.setUint16(4, 20, true);
    dv.setUint16(6, 0x0800, true);
    dv.setUint16(8, 0, true);
    dv.setUint16(10, 0, true);
    dv.setUint16(12, 0, true);
    dv.setUint32(14, crc, true);
    dv.setUint32(18, len, true);
    dv.setUint32(22, len, true);
    dv.setUint16(26, nameBytes.length, true);
    lh.set(nameBytes, 30);
    chunks.push(lh, f.data);

    const cd = new Uint8Array(46 + nameBytes.length);
    const cv = new DataView(cd.buffer);
    cv.setUint32(0, SIG_CEN, true);
    cv.setUint16(4, 20, true);
    cv.setUint16(6, 20, true);
    cv.setUint16(8, 0x0800, true);
    cv.setUint16(10, 0, true);
    cv.setUint32(16, crc, true);
    cv.setUint32(20, len, true);
    cv.setUint32(24, len, true);
    cv.setUint16(28, nameBytes.length, true);
    cv.setUint32(42, offset, true);
    cd.set(nameBytes, 46);
    central.push(cd);

    offset += lh.length + len;
  }

  const cdSize = central.reduce((a, b) => a + b.length, 0);
  const eocd = new Uint8Array(22);
  const ev = new DataView(eocd.buffer);
  ev.setUint32(0, SIG_EOCD, true);
  ev.setUint16(8, files.length, true);
  ev.setUint16(10, files.length, true);
  ev.setUint32(12, cdSize, true);
  ev.setUint32(16, offset, true);
  return new Blob([...chunks, ...central, eocd], { type: 'application/zip' });
}