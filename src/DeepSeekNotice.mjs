import { mkdir, readdir, rename, unlink, writeFile } from 'node:fs/promises';
import { homedir } from 'node:os';
import { basename, isAbsolute, join } from 'node:path';
import { createHash, randomUUID } from 'node:crypto';

export const name = 'codex-notice-deepseek';
export const inject = ['agents'];
const reasons = {
  completed: '正常结束；只表示本轮执行结束，具体结果请查看原聊天。',
  blocked: '因阻塞结束，请回原聊天查看尚需处理的事项。',
  'max-tokens': '达到本轮输出限制后结束，不能据此认为任务已完成。',
  aborted: '本轮已被取消或中断，具体原因请查看原聊天。',
  interrupted: '收到明确的本轮中断状态，请查看原聊天。',
  error: '因明确错误结束，请回原聊天查看错误详情。',
};

export function convert(session, event, roots) {
  if (event?.type !== 'turn/end' || !Array.isArray(roots) || !roots.some(agent => agent?.session?.id === session?.id)) return null;
  if (Number.isSafeInteger(session.firstLiveSeq) && (!Number.isSafeInteger(event.seq) || event.seq < session.firstLiveSeq)) return null;
  const id = session.id, turn = event.data?.turn, reason = event.data?.reason?.kind, cwd = session.header?.cwd;
  if (!/^[\w-]{1,100}$/.test(id ?? '') || !Number.isSafeInteger(turn) || turn < 0 || !Object.hasOwn(reasons, reason) || typeof cwd !== 'string' || !isAbsolute(cwd)) return null;
  return {
    Provider: 'deepseek', Kind: 'ended', Session: `dsh-${id}`, Turn: String(turn), Request: '',
    Id: createHash('sha256').update(`deepseek|${id}|${turn}|ended`).digest('hex'),
    Cwd: cwd, Project: `DeepSeek Harness · ${basename(cwd) || '工作区'}`,
    Summary: `DeepSeek Harness：${reasons[reason]}`, Source: 'session/event:turn/end',
    At: new Date().toISOString(), Order: Date.now() * 10000 + 621355968000000000,
  };
}

export function apply(ctx, config = {}) {
  const root = config.dataDirectory ?? join(homedir(), '.codex-notice', 'data');
  const status = join(root, 'deepseek-status.json');
  const compatible = typeof ctx.agents?.roots === 'function';
  let closed = false, queued = 0, pending = 0, lastError = '', tail = Promise.resolve(), reporting = Promise.resolve();
  const seen = new Set();
  const report = () => {
    if (closed) return Promise.resolve();
    const value = { protocol: 1, pid: process.pid, loaded: compatible, seen: new Date().toISOString(), queued, error: lastError || (compatible ? '' : 'unsupported_agents_api') };
    const temporary = `${status}.${randomUUID()}.tmp`;
    reporting = reporting.then(() => mkdir(root, { recursive: true })).then(() => writeFile(temporary, JSON.stringify(value), 'utf8')).then(() => rename(temporary, status)).catch(() => unlink(temporary).catch(() => {}));
    return reporting;
  };
  void report();
  const timer = setInterval(() => void report(), 30000);timer.unref();
  ctx.on('dispose', () => { closed = true; clearInterval(timer); });
  if (!compatible) return;
  ctx.on('session/event', (session, event) => {
    if (closed) return;
    let notification;
    try {
      const roots = ctx.agents.roots();
      if (!Array.isArray(roots) || roots.some(agent => typeof agent?.session?.id !== 'string')) throw new Error('unsupported_agents_api');
      notification = convert(session, event, roots);
      const replay = Number.isSafeInteger(session?.firstLiveSeq) && Number.isSafeInteger(event?.seq) && event.seq < session.firstLiveSeq;
      if (!notification && !replay && event?.type === 'turn/end' && roots.some(agent => agent?.session?.id === session?.id)) {
        lastError = 'unsupported_turn_end';void report();
      }
    }
    catch { lastError = 'unsupported_session_event';void report();return; }
    if (!notification || seen.has(notification.Id)) return;
    if (pending >= 64) { lastError = 'local_queue_busy';void report();return; }
    seen.add(notification.Id);if (seen.size > 2000) seen.delete(seen.values().next().value);
    pending++;
    tail = tail.then(async () => {
      const queue = join(root, 'queue');await mkdir(queue, { recursive: true });
      if ((await readdir(queue)).filter(file => file.endsWith('.json')).length >= 500) throw new Error('queue_full');
      const target = join(queue, `${randomUUID()}.json`), temporary = `${target}.tmp`;
      try { await writeFile(temporary, JSON.stringify(notification), 'utf8');await rename(temporary, target); }
      finally { await unlink(temporary).catch(() => {}); }
      queued++;lastError = '';
    }).catch(() => { lastError = 'local_capture_failed';seen.delete(notification.Id); })
      .finally(() => { pending--;void report(); });
    // Observe only: return immediately; no approval, steering, tool result or model call.
  });
}
