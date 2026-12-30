import assert from 'node:assert/strict';
import {createHash} from 'node:crypto';
import {execFileSync, spawn} from 'node:child_process';
import {mkdtempSync, readFileSync, rmSync} from 'node:fs';
import {tmpdir} from 'node:os';
import path from 'node:path';
import {once} from 'node:events';
import {parseReleaseTag} from './release-tag.mjs';

const [directory, tag, revision] = process.argv.slice(2);
const {version} = parseReleaseTag(tag);
assert.equal(process.platform, 'darwin');
assert.equal(process.arch, 'arm64');
assert.match(revision, /^[a-f0-9]{40}$/);
const {archive, ...metadata} = JSON.parse(readFileSync(path.join(directory, `fscript-lsp-${version}.json`)));
assert.equal(metadata.schemaVersion, 2);
assert.equal(metadata.repository, 'FScriptLang/LanguageServer');
assert.equal(metadata.revision, revision);
assert.equal(metadata.version, version);
assert.equal(archive.name, `fscript-lsp-${version}-dotnet.zip`);
const zip = path.resolve(directory, archive.name);
assert.equal(createHash('sha256').update(readFileSync(zip)).digest('hex'), archive.sha256);

const cwd = mkdtempSync(path.join(tmpdir(), 'lsp-'));
try {
  execFileSync('/usr/bin/unzip', ['-q', zip], {cwd});
  assert.deepEqual(JSON.parse(readFileSync(path.join(cwd, 'server.json'))), metadata);
  const server = spawn('dotnet', ['FScript.LanguageServer.dll'], {cwd, stdio: ['pipe', 'pipe', 'inherit'], timeout: 30000});
  const closed = once(server, 'close');
  function send(message) {
    const body = JSON.stringify({jsonrpc:'2.0', ...message});
    server.stdin.write(`Content-Length: ${Buffer.byteLength(body)}\r\n\r\n${body}`);
  }
  let pending = Buffer.alloc(0);
  let stage = 0;
  try {
    send({id:1, method:'initialize', params:{processId:null, rootUri:null, capabilities:{}}});
    for await (const chunk of server.stdout) {
      pending = Buffer.concat([pending, chunk]);
      while (pending.includes('\r\n\r\n')) {
        const start = pending.indexOf('\r\n\r\n') + 4;
        const length = Number(pending.subarray(0,start).toString().match(/Content-Length: *(\d+)/i)?.[1]);
        assert.ok(length > 0 && length < 1048576);
        if (pending.length < start + length) break;
        const reply = JSON.parse(pending.subarray(start, start + length));
        pending = pending.subarray(start + length);
        if (reply.method) continue;
        assert.equal(reply.id, ++stage);
        assert.equal(reply.error, undefined);
        if (stage === 1) {
          assert.ok(reply.result.capabilities);
          send({method:'initialized', params:{}});
          send({id:2, method:'shutdown'});
        } else {
          assert.equal(reply.result, null);
          send({method:'exit'});
          server.stdin.end();
        }
      }
    }
    assert.deepEqual(await closed, [0, null]);
    assert.equal(stage, 2);
    console.log('Verified LSP initialization and shutdown on macOS', version);
  } finally { server.kill(); }
} finally { rmSync(cwd, {recursive:true, force:true}); }
