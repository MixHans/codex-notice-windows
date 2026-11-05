import test from 'node:test';
import assert from 'node:assert/strict';
import { mkdtemp, readFile, readdir, rm, writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import { tmpdir } from 'node:os';
import { apply, convert } from '../src/DeepSeekNotice.mjs';

const session = { id: 'demo-main', header: { cwd: join(tmpdir(), '演示项目') }, firstLiveSeq: 4 };
const end = (kind = 'completed', turn = 1) => ({ type: 'turn/end', seq: 8, data: { turn, reason: { kind, error: { message: 'SECRET_RAW_ERROR' } } } });
const roots = [{ session }];
async function until(check) { for (let i = 0; i < 150; i++) { if (await check()) return; await new Promise(resolve => setTimeout(resolve, 20)); } throw new Error('local check timeout'); }
function context(rootSessions = roots) { const listeners = new Map();return { agents: { roots: () => rootSessions }, on(name, callback) { listeners.set(name, callback); }, emit(name, ...args) { return listeners.get(name)?.(...args); } }; }

test('only live root turn/end events are accepted; user forks remain eligible', () => {
  assert.equal(convert(session, { ...end(), type: 'step/end' }, roots), null);
  assert.equal(convert(session, end(), []), null);
  assert.equal(convert(session, { ...end(), seq: 1 }, roots), null);
  assert.equal(convert(session, end('future-protocol'), roots), null);
  assert.equal(convert(session, end('completed', '1'), roots), null);
  assert.equal(convert({ ...session, header: { cwd: 'relative' } }, end(), roots), null);
  const fork = { ...session, header: { ...session.header, parentSession: 'user-fork-parent' } };
  assert.ok(convert(fork, end(), [{ session: fork }]));
});
test('end reasons have explicit summaries, stable identity and no raw error forwarding', () => {
  for (const reason of ['completed', 'blocked', 'max-tokens', 'aborted', 'interrupted', 'error']) {
    const value = convert(session, end(reason), roots);
    assert.equal(value.Provider, 'deepseek');assert.equal(value.Kind, 'ended');assert.ok(value.Project.includes('DeepSeek Harness'));
    assert.equal(JSON.stringify(value).includes('SECRET_RAW_ERROR'), false);
    assert.equal(value.Id, convert(session, end(reason), roots).Id);
  }
  assert.notEqual(convert(session, end('completed', 1), roots).Id, convert(session, end('completed', 2), roots).Id);
  assert.match(convert(session, end('error'), roots).Summary, /错误/);
  assert.match(convert(session, end('aborted'), roots).Summary, /取消或中断/);
});
test('callback returns immediately; queued output is atomic, deduplicated and read-only', async () => {
  const directory = await mkdtemp(join(tmpdir(), 'CodexNotice-dsh-'));
  const ctx = context();try {
    apply(ctx, { dataDirectory: directory });
    assert.equal(ctx.emit('session/event', session, end()), undefined);
    ctx.emit('session/event', session, end());
    await until(async () => { try { return JSON.parse(await readFile(join(directory, 'deepseek-status.json'), 'utf8')).queued === 1; } catch { return false; } });
    const files = (await readdir(join(directory, 'queue'))).filter(file => file.endsWith('.json'));
    assert.equal(files.length, 1);const value = JSON.parse(await readFile(join(directory, 'queue', files[0]), 'utf8'));
    assert.equal(value.Session, 'dsh-demo-main');assert.equal(value.Kind, 'ended');assert.equal(value.Turn, '1');
    assert.equal(JSON.stringify(value).includes('permissionDecision'), false);
    ctx.emit('dispose');ctx.emit('session/event', session, end('completed', 2));
    assert.equal((await readdir(join(directory, 'queue'))).filter(file => file.endsWith('.json')).length, 1);
  } finally { ctx.emit('dispose');await rm(directory, { recursive: true }); }
});
test('unsupported root end schema is visible in diagnostics and never produces a false completion', async () => {
  const directory = await mkdtemp(join(tmpdir(), 'CodexNotice-dsh-'));const ctx = context();try {
    apply(ctx, { dataDirectory: directory });ctx.emit('session/event', session, end('new-version-reason'));
    await until(async () => { try { return JSON.parse(await readFile(join(directory, 'deepseek-status.json'), 'utf8')).error === 'unsupported_turn_end'; } catch { return false; } });
    assert.equal((await readdir(directory)).includes('queue'), false);
  } finally { ctx.emit('dispose');await rm(directory, { recursive: true }); }
});
test('local capture failure cannot throw through the host event callback', async () => {
  const directory = await mkdtemp(join(tmpdir(), 'CodexNotice-dsh-')),file=join(directory,'not-a-directory');await writeFile(file,'fixture');const ctx=context();try {
    apply(ctx,{dataDirectory:file});assert.equal(ctx.emit('session/event',session,end()),undefined);
    await new Promise(resolve=>setTimeout(resolve,150));
  }finally{ctx.emit('dispose');await rm(directory,{recursive:true});}
});
