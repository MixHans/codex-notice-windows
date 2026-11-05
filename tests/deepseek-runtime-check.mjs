import { pathToFileURL } from 'node:url';
import { join } from 'node:path';
import { mkdtemp, readFile, readdir, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { apply } from '../src/DeepSeekNotice.mjs';

const [packages, output] = process.argv.slice(2);
const load = name => import(pathToFileURL(join(packages, name, 'lib', 'index.js')).href);
const { Context } = await load('cordis');
const { SessionStore } = await load('dsh-session');
const ctx = new Context(), directory = await mkdtemp(join(tmpdir(), 'CodexNotice-dsh-runtime-'));
try {
  await ctx.plugin(SessionStore);
  const session = ctx.sessions.create('notification-runtime-fixture', { meta: { cwd: directory } });
  // This isolated context has no model, tool executor, persistence or connection to the user's running app.
  ctx.reflect.provide('agents', { roots: () => [{ session }] });
  const plugin = ctx.plugin({ name: 'notification-runtime-check', apply(observer) { apply(observer, { dataDirectory: directory }); } });
  await plugin;
  session.append('turn/start', { turn: 1 });
  session.append('turn/end', { turn: 1, reason: { kind: 'completed' } });
  let files=[];
  for(let i=0;i<100;i++){try{files=(await readdir(join(directory,'queue'))).filter(name=>name.endsWith('.json'));}catch{}if(files.length)break;await new Promise(resolve=>setTimeout(resolve,30));}
  if(files.length!==1)throw new Error('native_session_event_not_captured');
  const event=JSON.parse(await readFile(join(directory,'queue',files[0]),'utf8'));
  if(event.Provider!=='deepseek'||event.Kind!=='ended')throw new Error('native_event_shape_mismatch');
  await writeFile(output, JSON.stringify({ shippedSessionStore:true, event:'session/event:turn/end', captured:true, modelCalls:0, realUserChatsCreated:0, realWecomDelivery:false }));
}finally{await ctx.fiber.dispose();await new Promise(resolve=>setTimeout(resolve,100));await rm(directory,{recursive:true});}
