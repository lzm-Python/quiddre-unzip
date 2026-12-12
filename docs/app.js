import { ZipArchive, buildZip } from './zip.js';
import { QuPArchive } from './qup.js';

const $ = id => document.getElementById(id);
const drop = $('drop'), fileInput = $('file'), workspace = $('workspace');
const treeEl = $('tree'), countEl = $('count'), qEl = $('q');
const emptyEl = $('empty'), previewEl = $('preview');
const pvName = $('pvName'), pvBody = $('pvBody'), pvFoot = $('pvFoot'), metaEl = $('meta');

let archive = null;
let currentFile = null;
let formatName = 'ZIP 压缩包';
let selected = null;
let saveAllBtn = null;

/* ---------------- 工具 ---------------- */

function fmtSize(n) {
  if (n < 1024) return n + ' B';
  if (n < 1024 * 1024) return (n / 1024).toFixed(1) + ' KB';
  if (n < 1024 * 1024 * 1024) return (n / 1048576).toFixed(2) + ' MB';
  return (n / 1073741824).toFixed(2) + ' GB';
}

let toastTimer = null;
function toast(msg) {
  const t = $('toast');
  t.textContent = msg;
  t.hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { t.hidden = true; }, 2200);
}

function extOf(name) {
  const base = name.slice(name.lastIndexOf('/') + 1);
  const i = base.lastIndexOf('.');
  return i < 0 ? '' : base.slice(i + 1).toLowerCase();
}

const BASENAME = name => name.slice(name.lastIndexOf('/') + 1);

/* 文件类型判定 */
const TEXT_EXT = new Set(['txt', 'md', 'markdown', 'json', 'xml', 'html', 'htm', 'css', 'js', 'mjs', 'ts', 'jsx', 'tsx',
  'java', 'kt', 'cs', 'c', 'h', 'cpp', 'hpp', 'py', 'rb', 'go', 'rs', 'php', 'sh', 'bat', 'ps1', 'cmd',
  'ini', 'cfg', 'conf', 'yaml', 'yml', 'toml', 'properties', 'gradle', 'sql', 'log', 'csv', 'tsv',
  'gitignore', 'license', 'readme', 'pro', 'pri', 'vcxproj', 'csproj', 'sln', 'manifest', 'gradle', 'smali']);
const IMAGE_EXT = new Set(['png', 'jpg', 'jpeg', 'gif', 'webp', 'bmp', 'svg', 'ico', 'avif']);
const PDF_EXT = new Set(['pdf']);
const AUDIO_EXT = new Set(['mp3', 'wav', 'ogg', 'm4a', 'flac']);
const VIDEO_EXT = new Set(['mp4', 'webm', 'ogv']);

function kindOf(entry) {
  const e = extOf(entry.name);
  if (IMAGE_EXT.has(e)) return 'image';
  if (PDF_EXT.has(e)) return 'pdf';
  if (AUDIO_EXT.has(e)) return 'audio';
  if (VIDEO_EXT.has(e)) return 'video';
  if (TEXT_EXT.has(e)) return 'text';
  return 'binary';
}

/* ---------------- 图标 ---------------- */

const ICONS = {
  folder: '<path d="M2 5.2A1.2 1.2 0 0 1 3.2 4h3.1l1.3 1.4h5.2A1.2 1.2 0 0 1 14 6.6v6.2A1.2 1.2 0 0 1 12.8 14H3.2A1.2 1.2 0 0 1 2 12.8z" fill="none" stroke="#3B3E8F" stroke-width="1.3"/>',
  text: '<rect x="3" y="2" width="10" height="12" rx="1.4" fill="none" stroke="#6B6EA8" stroke-width="1.3"/><path d="M5.4 5.6h5.2M5.4 8h5.2M5.4 10.4h3.2" stroke="#6B6EA8" stroke-width="1.2" stroke-linecap="round"/>',
  image: '<rect x="2.5" y="3" width="11" height="10" rx="1.4" fill="none" stroke="#F5872E" stroke-width="1.3"/><circle cx="6" cy="6.4" r="1.1" fill="#F5872E"/><path d="M3.4 11.4l3-3.1 2 2 2.2-2.6 2.8 3.7" fill="none" stroke="#F5872E" stroke-width="1.2" stroke-linejoin="round"/>',
  archive: '<rect x="3" y="2.6" width="10" height="10.8" rx="1.4" fill="none" stroke="#3B3E8F" stroke-width="1.3"/><path d="M8 2.6v6.2M6.6 7.6L8 9.2l1.4-1.6" fill="none" stroke="#F5872E" stroke-width="1.3" stroke-linecap="round" stroke-linejoin="round"/>',
  binary: '<rect x="3" y="2.6" width="10" height="10.8" rx="1.4" fill="none" stroke="#9A9EAF" stroke-width="1.3"/><path d="M5.6 6.2l-.9.8.9.8M10.4 6.2l.9.8-.9.8M8.9 5.4l-1.8 4" fill="none" stroke="#9A9EAF" stroke-width="1.2" stroke-linecap="round" stroke-linejoin="round"/>'
};

function icon(kind) {
  return `<svg class="ico" viewBox="0 0 16 16" aria-hidden="true">${ICONS[kind] || ICONS.binary}</svg>`;
}

/* ---------------- 打开压缩包 ---------------- */

function readFactory(file) {
  return async (start, end) => {
    const buf = await file.slice(start, end).arrayBuffer();
    return new Uint8Array(buf);
  };
}

async function openFile(file) {
  if (!file) return;
  currentFile = file;
  drop.hidden = true;
  workspace.hidden = false;
  emptyEl.hidden = true;
  previewEl.hidden = true;
  countEl.textContent = '正在读目录…';
  metaEl.innerHTML = '';
  treeEl.innerHTML = '';

  try {
    // 先读头 4 字节认格式，QUP 看魔数，其余交给 ZIP 解析
    const head = await file.slice(0, 4).arrayBuffer();
    const h = new Uint8Array(head);
    const isQuP = h[0] === 0x51 && h[1] === 0x55 && h[2] === 0x50 && h[3] === 0x31;
    formatName = isQuP ? 'QUP 压缩包' : 'ZIP 压缩包';
    archive = isQuP
      ? await new QuPArchive(file.size, readFactory(file)).open()
      : await new ZipArchive(file.size, readFactory(file)).open();
  } catch (e) {
    drop.hidden = false;
    workspace.hidden = true;
    toast(e.message || '读不了这个文件');
    return;
  }

  const files = archive.entries.filter(e => !e.isDir);
  const rawSum = files.reduce((a, e) => a + e.size, 0);
  const compSum = formatName.startsWith('QUP') ? (file.size || 0) : files.reduce((a, e) => a + e.compressedSize, 0);
  const ratio = rawSum ? Math.round((1 - compSum / rawSum) * 100) : 0;

  metaEl.innerHTML = `<b>${escapeHtml(file.name)}</b> · ${formatName} · ${files.length} 个文件 · 原始 ${fmtSize(rawSum)} · 压缩后 ${fmtSize(apparentSize(file))}${ratio > 0 ? ` · 省 ${ratio}%` : ''}`;
  countEl.textContent = `${files.length} 个文件`;

  buildSaveAll();
  renderTree();
}

// 有些文件系统报的是 0，用实际压缩后大小兜底
function apparentSize(file) {
  const sum = archive.entries.reduce((a, e) => a + e.compressedSize, 0);
  return file.size || sum;
}

function escapeHtml(s) {
  return String(s).replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
}

function buildSaveAll() {
  if (saveAllBtn) saveAllBtn.remove();
  saveAllBtn = document.createElement('button');
  saveAllBtn.className = 'link';
  saveAllBtn.type = 'button';
  saveAllBtn.textContent = '全部解压';
  saveAllBtn.onclick = extractAll;
  document.querySelector('.list-head').insertBefore(saveAllBtn, $('clear'));
}

/* ---------------- 树 ---------------- */

function buildTree() {
  const root = { name: '', path: '', dirs: new Map(), files: [], entry: null };
  for (const e of archive.entries) {
    if (e.isDir && !e.name.replace(/\/$/, '')) continue;
    const parts = e.name.replace(/\/$/, '').split('/');
    let node = root;
    for (let i = 0; i < parts.length - 1; i++) {
      const p = parts[i];
      if (!node.dirs.has(p)) node.dirs.set(p, { name: p, path: node.path + p + '/', dirs: new Map(), files: [], entry: { name: node.path + p + '/', isDir: true, size: 0 } });
      node = node.dirs.get(p);
    }
    const base = parts[parts.length - 1];
    if (e.isDir) {
      if (!node.dirs.has(base)) node.dirs.set(base, { name: base, path: e.name, dirs: new Map(), files: [], entry: e });
    } else {
      node.files.push({ name: base, path: e.name, entry: e, dirs: new Map(), files: [] });
    }
  }
  return root;
}

const collator = new Intl.Collator('zh-Hans-CN', { numeric: true, sensitivity: 'base' });

function renderTree() {
  const root = buildTree();
  const q = qEl.value.trim().toLowerCase();
  const frag = document.createDocumentFragment();

  const walkInto = (node, depth, target) => {
    const dirs = [...node.dirs.values()].sort((a, b) => collator.compare(a.name, b.name));
    const files = [...node.files].sort((a, b) => collator.compare(a.name, b.name));
    for (const d of dirs) {
      const row = rowEl(d.name, '', depth, 'folder');
      row.classList.add('open');
      target.appendChild(row);
      const box = document.createElement('div');
      box.dataset.folder = d.path;
      target.appendChild(box);
      walkInto(d, depth + 1, box);
    }
    for (const f of files) {
      if (q && !f.path.toLowerCase().includes(q)) continue;
      target.appendChild(rowEl(f.name, fmtSize(f.entry.size), depth, 'file', f.entry));
    }
  };

  walkInto(root, 0, frag);
  treeEl.innerHTML = '';
  treeEl.appendChild(frag);
}

function rowEl(label, sizeText, depth, type, entry) {
  const row = document.createElement('div');
  row.className = 'row ' + type;
  row.style.paddingLeft = (8 + depth * 14) + 'px';
  let kind = 'folder';
  if (type === 'file') {
    kind = kindOf(entry);
    if (kind !== 'text' && kind !== 'image') kind = 'binary';
  }
  row.innerHTML = `${icon(kind)}<span class="name">${escapeHtml(label)}</span>` +
    (sizeText ? `<span class="size">${sizeText}</span>` : '');
  if (type === 'file') {
    row.dataset.path = entry.name;
    row.onclick = () => selectEntry(entry, row);
  }
  return row;
}

/* ---------------- 预览 ---------------- */

function clearActive() {
  treeEl.querySelectorAll('.row.active').forEach(r => r.classList.remove('active'));
}

async function selectEntry(entry, row) {
  clearActive();
  if (row) row.classList.add('active');
  selected = entry;

  previewEl.hidden = false;
  emptyEl.hidden = true;
  pvName.textContent = entry.name;
  pvBody.innerHTML = '<div class="notice">读取中…</div>';
  pvFoot.textContent = '';

  const kind = kindOf(entry);
  pvFoot.innerHTML = `<span>${fmtSize(entry.size)}</span><span>压缩后 ${fmtSize(entry.compressedSize)}</span>` +
    `<span>方式 ${entry.method === 0 ? 'STORE' : entry.method === 8 ? 'DEFLATE' : entry.method}</span>`;

  if (entry.size > 60 * 1024 * 1024 && kind !== 'image') {
    pvBody.innerHTML = `<div class="notice"><b>${fmtSize(entry.size)}</b> 太大，网页里不做整块预览。点右上角保存它，或用系统里的 Quiddre Unzip 打开。</div>`;
    return;
  }

  let data;
  try {
    data = await archive.read(entry);
  } catch (e) {
    pvBody.innerHTML = `<div class="notice">读不出来：${escapeHtml(e.message)}</div>`;
    return;
  }

  if (kind === 'image') return showImage(entry, data);
  if (kind === 'pdf') return showBlob(entry, data, 'application/pdf', 'iframe');
  if (kind === 'audio') return showBlob(entry, data, 'audio/mpeg', 'audio');
  if (kind === 'video') return showBlob(entry, data, 'video/mp4', 'video');

  const text = kind === 'text' ? decodeText(data) : (isProbablyText(data) ? decodeText(data) : null);
  if (text !== null && data.length <= 2 * 1024 * 1024) {
    pvBody.innerHTML = '';
    const pre = document.createElement('pre');
    pre.textContent = text;
    pvBody.appendChild(pre);
    pvFoot.insertAdjacentHTML('beforeend', `<span>${text.split('\n').length} 行</span><span>UTF-8 / GBK 自动识别</span>`);
    return;
  }

  showHex(data);
  if (kind === 'text') {
    pvFoot.insertAdjacentHTML('beforeend', '<span>文件太大，只显示前 8 KB</span>');
  }
}

function decodeText(bytes) {
  try { return new TextDecoder('utf-8', { fatal: true }).decode(bytes); } catch (e) { }
  try { return new TextDecoder('gbk').decode(bytes); } catch (e) { }
  return new TextDecoder('utf-8').decode(bytes);
}

function isProbablyText(bytes) {
  const n = Math.min(bytes.length, 8192);
  let bad = 0;
  for (let i = 0; i < n; i++) {
    const b = bytes[i];
    if (b === 0) return false;
    if (b < 9 || (b > 13 && b < 32)) bad++;
  }
  return bad / Math.max(n, 1) < 0.02;
}

function showImage(entry, data) {
  const blob = new Blob([data], { type: 'image/' + (extOf(entry.name) === 'svg' ? 'svg+xml' : extOf(entry.name)) });
  const url = URL.createObjectURL(blob);
  pvBody.innerHTML = `<div class="imgwrap"><img src="${url}" alt=""></div>`;
  pvFoot.insertAdjacentHTML('beforeend', `<span>${blob.type || 'image'}</span>`);
}

function showBlob(entry, data, type, tag) {
  const blob = new Blob([data], { type });
  const url = URL.createObjectURL(blob);
  if (tag === 'iframe') pvBody.innerHTML = `<iframe src="${url}" title="预览"></iframe>`;
  else {
    pvBody.innerHTML = `<div class="imgwrap"><${tag} src="${url}" controls style="max-width:100%"></${tag}></div>`;
  }
}

function showHex(data) {
  const n = Math.min(data.length, 8192);
  const lines = [];
  for (let i = 0; i < n; i += 16) {
    const slice = data.subarray(i, Math.min(i + 16, n));
    const hex = [...slice].map(b => b.toString(16).padStart(2, '0')).join(' ').padEnd(47, ' ');
    const ascii = [...slice].map(b => (b >= 32 && b < 127 ? String.fromCharCode(b) : '.')).join('').replace(/</g, '&lt;');
    lines.push(`<span class="off">${i.toString(16).padStart(8, '0')}</span>  ${hex}  <span class="txt">${ascii}</span>`);
  }
  pvBody.innerHTML = `<div class="hex">${lines.join('\n')}</div>`;
}

/* ---------------- 保存 ---------------- */

function download(blob, name) {
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = name;
  document.body.appendChild(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 4000);
}

$('saveOne').onclick = async () => {
  if (!selected) return;
  try {
    const data = await archive.read(selected);
    download(new Blob([data]), BASENAME(selected.name));
    toast('已保存 ' + BASENAME(selected.name));
  } catch (e) {
    toast(e.message);
  }
};

async function extractAll() {
  const files = archive.entries.filter(e => !e.isDir);
  if (!files.length) return;
  saveAllBtn.disabled = true;
  saveAllBtn.textContent = '打包中…';
  try {
    const out = [];
    for (let i = 0; i < files.length; i++) {
      const e = files[i];
      saveAllBtn.textContent = `打包 ${i + 1}/${files.length}`;
      if (e.encrypted) continue;
      const data = await archive.read(e);
      out.push({ name: e.name, data });
    }
    const base = currentFile.name.replace(/\.[^.]+$/, '');
    download(buildZip(out), base + '-解压.zip');
    toast(`已打包 ${out.length} 个文件`);
  } catch (e) {
    toast(e.message || '打包失败');
  } finally {
    saveAllBtn.disabled = false;
    saveAllBtn.textContent = '全部解压';
  }
}

/* ---------------- 事件 ---------------- */

drop.onclick = () => fileInput.click();
fileInput.onchange = () => {
  const f = fileInput.files[0];
  if (f) openFile(f);
  fileInput.value = '';
};

['dragenter', 'dragover'].forEach(ev => window.addEventListener(ev, e => {
  e.preventDefault();
  drop.classList.add('hot');
}));
['dragleave', 'drop'].forEach(ev => window.addEventListener(ev, e => {
  e.preventDefault();
  if (ev === 'dragleave' && e.relatedTarget) return;
  drop.classList.remove('hot');
}));
window.addEventListener('drop', e => {
  const f = e.dataTransfer?.files?.[0];
  if (!f) return;
  openFile(f);
});

$('clear').onclick = () => {
  archive = null; selected = null; currentFile = null;
  workspace.hidden = true;
  drop.hidden = false;
  metaEl.innerHTML = '';
  treeEl.innerHTML = '';
  if (saveAllBtn) { saveAllBtn.remove(); saveAllBtn = null; }
};

let qTimer = null;
qEl.oninput = () => {
  if (!archive) return;
  clearTimeout(qTimer);
  qTimer = setTimeout(renderTree, 120);
};

qEl.onkeydown = e => { if (e.key === 'Escape') { qEl.value = ''; renderTree(); } };

document.addEventListener('keydown', e => {
  if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'o') {
    e.preventDefault();
    fileInput.click();
  }
});