// コメントだけを変えたことを確かめる：base の版と作業ツリーの版から、コメントと文字列の外の空白を除いて比べる。
// 使い方: node comment-diff.mjs <baseRef> [リポジトリのパス]
//   base から変わった .cs / .xaml を全部調べ、コメント以外が違うファイルを挙げる。違いが無ければ exit 0。
import { execFileSync } from 'node:child_process';
import { readFileSync, existsSync } from 'node:fs';
import { join } from 'node:path';

const [base, repo = process.cwd()] = process.argv.slice(2);
if (!base) { console.error('usage: node comment-diff.mjs <baseRef> [repo]'); process.exit(2); }
const git = (...a) => execFileSync('git', ['-C', repo, ...a], { encoding: 'utf8', maxBuffer: 1 << 28 });

function stripCs(s) {
  let out = '', i = 0;
  const n = s.length;
  function code(stopAtBrace) {
    let depth = 0;
    while (i < n) {
      const c = s[i], d = s[i + 1];
      if (stopAtBrace) {
        if (c === '{') depth++;
        else if (c === '}') { if (depth === 0) return; depth--; }
      }
      if (c === '/' && d === '/') { while (i < n && s[i] !== '\n') i++; continue; }
      if (c === '/' && d === '*') { i += 2; while (i < n && !(s[i] === '*' && s[i + 1] === '/')) i++; i += 2; continue; }
      if (/\s/.test(c)) { i++; continue; }
      if (c === '\'') { // 文字リテラル
        out += c; i++;
        while (i < n && s[i] !== '\'') { if (s[i] === '\\') { out += s[i]; i++; } out += s[i]; i++; }
        out += '\''; i++; continue;
      }
      // 文字列の始まり：$ と @ の並びの後に "
      const m = /^(\$*@?\$*)"/.exec(s.slice(i, i + 8));
      if (m && (c === '"' || c === '$' || c === '@')) { str(m[1]); continue; }
      out += c; i++;
    }
  }
  function str(prefix) {
    out += prefix; i += prefix.length;
    const interp = prefix.includes('$');
    const verbatim = prefix.includes('@');
    let q = 0; while (s[i + q] === '"') q++;
    if (q >= 3) { // 生文字列
      out += '"'.repeat(q); i += q;
      const close = '"'.repeat(q);
      const dollars = (prefix.match(/\$/g) || []).length;
      while (i < n && s.slice(i, i + q) !== close) {
        if (interp && s.slice(i, i + dollars) === '{'.repeat(dollars)) { out += s.slice(i, i + dollars); i += dollars; code(true); out += '}'.repeat(dollars); i += dollars; continue; }
        out += s[i]; i++;
      }
      out += close; i += q; return;
    }
    out += '"'; i++;
    while (i < n) {
      const c = s[i];
      if (verbatim && c === '"' && s[i + 1] === '"') { out += '""'; i += 2; continue; }
      if (!verbatim && c === '\\') { out += c + s[i + 1]; i += 2; continue; }
      if (interp && c === '{' && s[i + 1] === '{') { out += '{{'; i += 2; continue; }
      if (interp && c === '{') { out += '{'; i++; code(true); out += '}'; i++; continue; }
      if (c === '"') { out += '"'; i++; return; }
      out += c; i++;
    }
  }
  code(false);
  return out;
}

function stripXaml(s) {
  return s.replace(/<!--[\s\S]*?-->/g, '').replace(/>\s+</g, '><').replace(/\s+/g, ' ').trim();
}

const files = git('diff', '--name-only', base, '--', '*.cs', '*.xaml').split('\n').filter(Boolean);
let bad = 0;
for (const f of files) {
  const p = join(repo, f);
  if (!existsSync(p)) { console.log('削除: ' + f); bad++; continue; }
  let old;
  try { old = git('show', `${base}:${f}`); } catch { console.log('新規: ' + f); bad++; continue; }
  const now = readFileSync(p, 'utf8').replace(/^\uFEFF/, '');
  old = old.replace(/^\uFEFF/, '');
  const strip = f.endsWith('.xaml') ? stripXaml : stripCs;
  if (strip(old) !== strip(now)) { console.log('コード差あり: ' + f); bad++; }
}
console.log(`${files.length} ファイルを比べた。コード差 ${bad} 件`);
process.exit(bad ? 1 : 0);
