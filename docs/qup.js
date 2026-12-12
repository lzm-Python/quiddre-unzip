// Quiddre Unified Pack (QUP1) —— 自建容器 + 自研 DEFLATE 编码器
// 容器是自己定义的：魔数 + 4MB 块序列 + 尾部文件表
// 压缩层用本文件实现的 LZ77 + 动态 Huffman（输出标准 deflate 流，任何 zlib 都能解）

import { inflateRaw, crc32 } from './zip.js';

/* ---------------- 常量表 ---------------- */

const LBASE = [3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258];
const LEXTRA = [0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0];
const DBASE = [1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577];
const DEXTRA = [0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13];
const CLORDER = [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15];

// 长度 / 距离 反查表
const LEN_CODE = new Uint8Array(259);   // 3..258
const LEN_XTRA = new Uint8Array(259);
const LEN_VAL = new Uint16Array(259);
for (let i = 0; i < 29; i++) {
  const span = 1 << LEXTRA[i];
  for (let k = 0; k < span; k++) {
    const v = LBASE[i] + k;
    if (v >= 3 && v <= 258) { LEN_CODE[v] = i; LEN_XTRA[v] = LEXTRA[i]; LEN_VAL[v] = k; }
  }
}
const DIST_CODE = new Uint8Array(32769);
const DIST_XTRA = new Uint8Array(32769);
const DIST_VAL = new Uint16Array(32769);
for (let i = 0; i < 30; i++) {
  const span = 1 << DEXTRA[i];
  for (let k = 0; k < span; k++) {
    const v = DBASE[i] + k;
    if (v >= 1 && v <= 32768) { DIST_CODE[v] = i; DIST_XTRA[v] = DEXTRA[i]; DIST_VAL[v] = k; }
  }
}

/* ---------------- 位写入 ---------------- */

class BitWriter {
  constructor(cap) {
    this.buf = new Uint8Array(cap || 1 << 18);
    this.len = 0;
    this.acc = 0;
    this.nb = 0;
  }
  ensure(n) {
    if (this.len + n <= this.buf.length) return;
    let size = this.buf.length * 2;
    while (size < this.len + n) size *= 2;
    const nb = new Uint8Array(size);
    nb.set(this.buf.subarray(0, this.len));
    this.buf = nb;
  }
  bits(v, n) {
    if (!n) return;
    this.acc |= v << this.nb;
    this.nb += n;
    while (this.nb >= 8) {
      this.ensure(1);
      this.buf[this.len++] = this.acc & 0xFF;
      this.acc >>>= 8;
      this.nb -= 8;
    }
  }
  // Huffman 码是 MSB-first，位流是 LSB-first，所以要反序写入
  code(code, len) {
    let r = 0, c = code;
    for (let i = 0; i < len; i++) { r = (r << 1) | (c & 1); c >>= 1; }
    this.bits(r, len);
  }
  align() {
    if (this.nb > 0) { this.ensure(1); this.buf[this.len++] = this.acc & 0xFF; this.acc = 0; this.nb = 0; }
  }
  done() { this.align(); return this.buf.subarray(0, this.len); }
}

/* ---------------- Huffman 构造（限长） ---------------- */

function huffLengths(freq, maxBits, minTwo) {
  const n = freq.length;
  const lens = new Uint8Array(n);
  const used = [];
  for (let i = 0; i < n; i++) if (freq[i]) used.push(i);
  if (!used.length) return lens;
  if (used.length === 1) {
    lens[used[0]] = 1;
    if (minTwo) {
      const alt = used[0] === 0 ? 1 : 0;
      if (alt < n) lens[alt] = 1;
    }
    return lens;
  }

  // 朴素合并建树
  const q = used.map(s => ({ f: freq[s], s, l: null, r: null }));
  while (q.length > 1) {
    let ai = 0, bi = 1;
    if (q[1].f < q[0].f) { ai = 1; bi = 0; }
    for (let i = 2; i < q.length; i++) {
      if (q[i].f < q[ai].f) { bi = ai; ai = i; }
      else if (q[i].f < q[bi].f) { bi = i; }
    }
    const a = q[ai], b = q[bi];
    const nn = { f: a.f + b.f, l: a, r: b, s: undefined };
    const hi = ai > bi ? ai : bi, lo = ai > bi ? bi : ai;
    q.splice(hi, 1);
    q.splice(lo, 1);
    q.push(nn);
  }

  const depth = new Int32Array(n);
  const stack = [[q[0], 0]];
  while (stack.length) {
    const it = stack.pop();
    const node = it[0], d = it[1];
    if (node.s !== undefined) depth[node.s] = d;
    else stack.push([node.l, d + 1], [node.r, d + 1]);
  }

  const bl = new Array(maxBits + 2).fill(0);
  let overflow = 0;
  for (const s of used) {
    let d = depth[s];
    if (d < 1) d = 1;
    if (d > maxBits) { d = maxBits; overflow++; }
    bl[d]++;
  }
  while (overflow > 0) {
    let bits = maxBits - 1;
    while (bits > 0 && bl[bits] === 0) bits--;
    bl[bits]--;
    bl[bits + 1] += 2;
    bl[maxBits]--;
    overflow -= 2;
  }

  const sorted = used.slice().sort((x, y) => freq[x] - freq[y] || x - y);
  let si = 0;
  for (let bits = maxBits; bits >= 1; bits--) {
    for (let k = 0; k < bl[bits]; k++) lens[sorted[si++]] = bits;
  }
  return lens;
}

function canonicalCodes(lens) {
  let maxLen = 0;
  for (const l of lens) if (l > maxLen) maxLen = l;
  const blCount = new Array(maxLen + 1).fill(0);
  for (const l of lens) if (l) blCount[l]++;
  const next = new Array(maxLen + 2).fill(0);
  let code = 0;
  for (let bits = 1; bits <= maxLen; bits++) {
    code = (code + blCount[bits - 1]) << 1;
    next[bits] = code;
  }
  const codes = new Uint16Array(lens.length);
  for (let i = 0; i < lens.length; i++) {
    const l = lens[i];
    if (l) codes[i] = next[l]++;
  }
  return { codes, lens };
}

// 码长序列的 RLE（16/17/18）
function rleLengths(lens) {
  const out = [];
  let i = 0;
  while (i < lens.length) {
    const v = lens[i];
    let run = 1;
    while (i + run < lens.length && lens[i + run] === v) run++;
    if (v === 0) {
      let r = run;
      while (r >= 11) { const k = Math.min(r, 138); out.push([18, k - 11, 7]); r -= k; }
      while (r >= 3) { const k = Math.min(r, 10); out.push([17, k - 3, 3]); r -= k; }
      while (r-- > 0) out.push([0, 0, 0]);
    } else {
      out.push([v, 0, 0]);
      let r = run - 1;
      while (r >= 3) { const k = Math.min(r, 6); out.push([16, k - 3, 2]); r -= k; }
      while (r-- > 0) out.push([v, 0, 0]);
    }
    i += run;
  }
  return out;
}

/* ---------------- LZ77 ---------------- */

const MAX_MATCH = 258;
const MIN_MATCH = 3;
const WSIZE = 32768;
const HBITS = 15;
const HSIZE = 1 << HBITS;
const MAX_CHAIN = 128;

function lz77(raw) {
  const n = raw.length;
  const tLit = new Uint16Array(n + 1);
  const tDist = new Uint16Array(n + 1);
  let nt = 0;

  const head = new Int32Array(HSIZE).fill(-1);
  const prev = new Int32Array(n + 1).fill(-1);

  const hashAt = p => ((raw[p] << 10) ^ (raw[p + 1] << 5) ^ raw[p + 2]) & (HSIZE - 1);

  let p = 0;
  while (p < n) {
    let bestLen = 0, bestDist = 0;
    if (p + MIN_MATCH <= n) {
      const h = hashAt(p);
      let chain = head[h];
      let depth = 0;
      const limit = Math.min(MAX_MATCH, n - p);
      while (chain >= 0 && depth++ < MAX_CHAIN) {
        const dist = p - chain;
        if (dist > WSIZE) break;
        // 先看最长候选位置的字节，快速失败
        if (raw[chain + bestLen] === raw[p + bestLen]) {
          let l = 0;
          while (l < limit && raw[chain + l] === raw[p + l]) l++;
          if (l > bestLen) {
            bestLen = l; bestDist = dist;
            if (l >= limit) break;
          }
        }
        chain = prev[chain];
      }
    }

    if (bestLen >= MIN_MATCH) {
      tLit[nt] = bestLen;
      tDist[nt] = bestDist;
      nt++;
      // 把这一段都塞进哈希链
      const end = Math.min(p + bestLen, n - MIN_MATCH);
      for (let k = p; k < end; k++) {
        const h = hashAt(k);
        prev[k] = head[h];
        head[h] = k;
      }
      p += bestLen;
    } else {
      tLit[nt] = raw[p];
      tDist[nt] = 0;
      nt++;
      if (p + MIN_MATCH <= n) {
        const h = hashAt(p);
        prev[p] = head[h];
        head[h] = p;
      }
      p++;
    }
  }
  return { tLit, tDist, count: nt };
}

/* ---------------- DEFLATE 编码 ---------------- */

export function deflateEncode(raw) {
  const bw = new BitWriter(raw.length + 1024);
  const { tLit, tDist, count } = lz77(raw);

  const litFreq = new Uint32Array(286);
  const distFreq = new Uint32Array(30);
  for (let i = 0; i < count; i++) {
    const d = tDist[i];
    if (d === 0) litFreq[tLit[i]]++;
    else {
      litFreq[257 + LEN_CODE[tLit[i]]]++;
      distFreq[DIST_CODE[d]]++;
    }
  }
  litFreq[256] = litFreq[256] || 1;

  const litLens = huffLengths(litFreq, 15, true);
  if (!distFreq.some(v => v)) distFreq[0] = 1;
  const distLens = huffLengths(distFreq, 15, false);

  const litCode = canonicalCodes(litLens);
  const distCode = canonicalCodes(distLens);

  // 头部范围
  let hlit = 286;
  while (hlit > 257 && litLens[hlit - 1] === 0) hlit--;
  let hdist = 30;
  while (hdist > 1 && distLens[hdist - 1] === 0) hdist--;

  const seq = new Uint8Array(hlit + hdist);
  seq.set(litLens.subarray(0, hlit), 0);
  seq.set(distLens.subarray(0, hdist), hlit);
  const rle = rleLengths(seq);

  const clFreq = new Uint32Array(19);
  for (const it of rle) clFreq[it[0]]++;

  let hclen = 19;
  while (hclen > 4 && clFreq[CLORDER[hclen - 1]] === 0) hclen--;
  const clLens = huffLengths(clFreq, 7, false);
  const clCode = canonicalCodes(clLens);

  bw.bits(1, 1);   // BFINAL
  bw.bits(2, 2);   // BTYPE = 动态 Huffman
  bw.bits(hlit - 257, 5);
  bw.bits(hdist - 1, 5);
  bw.bits(hclen - 4, 4);
  for (let i = 0; i < hclen; i++) bw.bits(clLens[CLORDER[i]], 3);
  for (const it of rle) {
    const sym = it[0];
    bw.code(clCode.codes[sym], clCode.lens[sym]);
    if (it[2]) bw.bits(it[1], it[2]);
  }

  for (let i = 0; i < count; i++) {
    const d = tDist[i];
    if (d === 0) {
      const s = tLit[i];
      bw.code(litCode.codes[s], litCode.lens[s]);
    } else {
      const len = tLit[i];
      const li = LEN_CODE[len];
      const ls = 257 + li;
      bw.code(litCode.codes[ls], litCode.lens[ls]);
      if (LEXTRA[li]) bw.bits(LEN_VAL[len], LEXTRA[li]);
      const di = DIST_CODE[d];
      bw.code(distCode.codes[di], distCode.lens[di]);
      if (DEXTRA[di]) bw.bits(DIST_VAL[d], DEXTRA[di]);
    }
  }
  bw.code(litCode.codes[256], litCode.lens[256]);

  return bw.done();
}

/* ---------------- QUP1 容器 ---------------- */

const MAGIC = [0x51, 0x55, 0x50, 0x31]; // "QUP1"
const BLOCK_SIZE = 4 << 20;            // 每块 4 MB 原始数据
const HEADER = 16;
const BLOCK_DESC = 16;

const encName = new TextEncoder();
const decName = new TextDecoder('utf-8');

function writeU32(view, off, v) { view.setUint32(off, v >>> 0, true); }
function writeU64(view, off, v) { view.setUint32(off, v >>> 0, true); view.setUint32(off + 4, Math.floor(v / 4294967296), true); }

// files: [{ name: string, data: Uint8Array }]
export function qupBuild(files) {
  let total = 0;
  for (const f of files) total += f.data.length;
  if (total > 4 * 1024 * 1024 * 1024 * 1024) throw new Error('包太大');

  const all = new Uint8Array(total);
  const recs = [];
  let off = 0;
  for (const f of files) {
    recs.push({ name: f.name, start: off, size: f.data.length, crc: crc32(f.data) });
    all.set(f.data, off);
    off += f.data.length;
  }

  const nBlocks = Math.max(1, Math.ceil(total / BLOCK_SIZE));
  const blocks = [];
  for (let i = 0; i < nBlocks; i++) {
    const start = i * BLOCK_SIZE;
    const raw = all.subarray(start, Math.min(start + BLOCK_SIZE, total));
    const comp = deflateEncode(raw);
    const store = comp.length >= raw.length;
    blocks.push({
      rawSize: raw.length,
      compSize: store ? raw.length : comp.length,
      method: store ? 0 : 1,
      crc: crc32(raw),
      data: store ? raw : comp
    });
  }

  let compTotal = 0;
  for (const b of blocks) compTotal += b.compSize;

  const tableSize = recs.reduce((a, r) => a + 2 + encName.encode(r.name).length + 20, 0);
  const size = HEADER + nBlocks * BLOCK_DESC + compTotal + tableSize;
  const out = new Uint8Array(size);
  const dv = new DataView(out.buffer);

  out[0] = MAGIC[0]; out[1] = MAGIC[1]; out[2] = MAGIC[2]; out[3] = MAGIC[3];
  out[4] = 1;      // 版本
  out[5] = 0;      // 标志
  writeU32(dv, 8, nBlocks);
  writeU32(dv, 12, recs.length);

  let p = HEADER;
  for (const b of blocks) {
    writeU32(dv, p, b.rawSize);
    writeU32(dv, p + 4, b.compSize);
    out[p + 8] = b.method;
    out[p + 9] = 0; out[p + 10] = 0; out[p + 11] = 0;
    writeU32(dv, p + 12, b.crc);
    p += BLOCK_DESC;
  }
  for (const b of blocks) {
    out.set(b.data, p);
    p += b.compSize;
  }
  for (const r of recs) {
    const nb = encName.encode(r.name);
    dv.setUint16(p, nb.length, true);
    p += 2;
    out.set(nb, p);
    p += nb.length;
    writeU32(dv, p, Math.floor(r.start / BLOCK_SIZE)); p += 4;
    writeU32(dv, p, r.start % BLOCK_SIZE); p += 4;
    writeU64(dv, p, r.size); p += 8;
    writeU32(dv, p, r.crc); p += 4;
  }
  return out;
}

export class QuPArchive {
  constructor(size, read) {
    this.size = size;
    this._read = read;
    this.entries = [];
  }

  async open() {
    const head = await this._read(0, HEADER);
    if (head.length < HEADER) throw new Error('文件太小，不是 QUP');
    if (head[0] !== MAGIC[0] || head[1] !== MAGIC[1] || head[2] !== MAGIC[2] || head[3] !== MAGIC[3]) {
      throw new Error('不是 QUP 包');
    }
    const dv = new DataView(head.buffer, head.byteOffset, HEADER);
    const ver = head[4];
    if (ver !== 1) throw new Error('QUP 版本 ' + ver + ' 读不了');
    this.blockCount = dv.getUint32(8, true);
    const fileCount = dv.getUint32(12, true);
    if (!this.blockCount) throw new Error('包是空的');

    const desc = await this._read(HEADER, HEADER + this.blockCount * BLOCK_DESC);
    const dd = new DataView(desc.buffer, desc.byteOffset, desc.length);
    this.blocks = [];
    let dataOff = HEADER + this.blockCount * BLOCK_DESC;
    for (let i = 0; i < this.blockCount; i++) {
      const p = i * BLOCK_DESC;
      const b = {
        rawSize: dd.getUint32(p, true),
        compSize: dd.getUint32(p + 4, true),
        method: desc[p + 8],
        crc: dd.getUint32(p + 12, true),
        offset: dataOff
      };
      dataOff += b.compSize;
      this.blocks.push(b);
    }

    const table = await this._read(dataOff, this.size);
    const td = new DataView(table.buffer, table.byteOffset, table.length);
    let p = 0;
    for (let i = 0; i < fileCount; i++) {
      if (p + 2 > table.length) break;
      const nlen = td.getUint16(p, true);
      p += 2;
      const name = decName.decode(table.subarray(p, p + nlen));
      p += nlen;
      const bi = td.getUint32(p, true); p += 4;
      const inBlock = td.getUint32(p, true); p += 4;
      const size = td.getUint32(p, true) + td.getUint32(p + 4, true) * 4294967296; p += 8;
      const crc = td.getUint32(p, true); p += 4;
      this.entries.push({
        name, isDir: name.endsWith('/'), encrypted: false,
        size, crc,
        compressedSize: size,
        method: this.blocks[bi] ? this.blocks[bi].method : 0,
        blockIndex: bi, offsetInBlock: inBlock,
        time: null
      });
    }
    if (!this.entries.length) throw new Error('包里没有文件');
    return this;
  }

  // 解出某一块的原始数据（带缓存，最多留 24 块，约 96 MB）
  async _raw(i) {
    if (!this._rawCache) this._rawCache = new Map();
    if (this._rawCache.has(i)) {
      const hit = this._rawCache.get(i);
      this._rawCache.delete(i); this._rawCache.set(i, hit);   // 挪到队尾，算最近用过
      return hit;
    }
    const b = this.blocks[i];
    const data = await this._read(b.offset, b.offset + b.compSize);
    let out;
    if (b.method === 0) out = data;
    else if (b.method === 1) out = inflateRaw(data);
    else throw new Error('未知压缩方式 ' + b.method);
    if (b.crc && crc32(out) !== b.crc) throw new Error('第 ' + (i + 1) + ' 块校验失败，文件可能损坏');
    this._rawCache.set(i, out);
    if (this._rawCache.size > 24) this._rawCache.delete(this._rawCache.keys().next().value);
    return out;
  }

  async read(entry) {
    if (!entry.size) return new Uint8Array(0);
    let left = entry.size;
    let bi = entry.blockIndex;
    let pos = entry.offsetInBlock;
    const out = new Uint8Array(entry.size);
    let writ = 0;
    while (left > 0) {
      const blk = await this._raw(bi);
      const take = Math.min(left, blk.length - pos);
      out.set(blk.subarray(pos, pos + take), writ);
      writ += take;
      left -= take;
      bi++;
      pos = 0;
    }
    return out;
  }

  verify(entry, data) {
    if (!entry.crc) return true;
    return crc32(data) === entry.crc;
  }
}