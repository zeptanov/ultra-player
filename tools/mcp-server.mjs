#!/usr/bin/env node
/*
 * Ultra Player MCP server (stdio, JSON-RPC 2.0, no dependencies).
 * Bridges MCP tools to the running Ultra window through its local named pipe
 * "UltraMediaPlayer.Mcp" (or "UltraMediaPlayer.Mcp.<ULTRA_PROFILE>").
 *
 * Run:  node mcp-server.mjs
 * Wire: any MCP client (Multitool, OpenCode, Claude Desktop, ...) as a local stdio command.
 */

import net from 'node:net';
import process from 'node:process';

const PROFILE = process.env.ULTRA_PROFILE || '';
const PIPE = '\\\\.\\pipe\\UltraMediaPlayer.Mcp' + (PROFILE ? '.' + PROFILE : '');

// ---------- pipe bridge ----------

function callUltra(cmd, args = {}, timeoutMs = 6000) {
  return new Promise((resolve, reject) => {
    let settled = false;
    let attempt = 0;
    let sock = null;
    let buf = '';
    let retrying = false;
    let timer = null;
    const finish = (err, val) => {
      if (settled) return;
      settled = true;
      if (timer) clearTimeout(timer);
      try { if (sock) sock.destroy(); } catch {}
      err ? reject(err) : resolve(val);
    };
    const retryable = new Set(['ENOENT', 'ECONNREFUSED', 'EPIPE', 'EOF', 'ECONNRESET', 'ERR_STREAM_DESTROYED']);
    const connect = () => {
      attempt++;
      retrying = false;
      buf = '';
      const s = net.connect(PIPE);
      sock = s;
      s.setEncoding('utf8');
      s.on('connect', () => {
        try { s.write(JSON.stringify({ id: attempt, cmd, args }) + '\n'); } catch (e) { finish(new Error('Write failed: ' + e.message)); }
      });
      s.on('data', (chunk) => {
        buf += chunk;
        const nl = buf.indexOf('\n');
        if (nl >= 0) {
          const line = buf.slice(0, nl).trim();
          try {
            const msg = JSON.parse(line);
            if (msg.ok) finish(null, msg.result);
            else finish(new Error(msg.error || 'Ultra error'));
          } catch (e) { finish(new Error('Bad response from Ultra: ' + line.slice(0, 200))); }
        }
      });
      s.on('error', (e) => {
        if (!settled && attempt < 8 && retryable.has(e.code)) {
          // Ultra's pipe listener is re-created right after every connection: a quick reconnect
          // can briefly hit "pipe not found" or a closed socket — just retry.
          retrying = true;
          try { s.destroy(); } catch {}
          setTimeout(connect, 120);
          return;
        }
        finish(new Error('Cannot connect to Ultra: ' + e.message + (e.code ? ' (' + e.code + ')' : '')));
      });
      s.on('close', () => { if (!settled && !retrying) finish(new Error('Connection closed')); });
    };
    timer = setTimeout(() => finish(new Error('Ultra did not answer in time (is Ultra running with the MCP channel enabled?)')), timeoutMs);
    connect();
  });
}

// ---------- tools ----------

const S = (props = {}, req = []) => ({ type: 'object', properties: props, required: req });
const num = (d) => ({ type: 'number', description: d });
const str = (d) => ({ type: 'string', description: d });

const tools = [
  {
    name: 'ultra_status',
    description: 'Current Ultra player state: what is playing (title, position, duration, volume, speed, play/pause), queue info, window mode.',
    inputSchema: S(),
    handler: async () => callUltra('status'),
  },
  {
    name: 'ultra_open',
    description: 'Open a file, folder or URL in Ultra and start playing. Use for local media paths (mp4/mkv/mp3/...) or video page URLs (YouTube, VK Video, ...).',
    inputSchema: S({ target: str('File path, folder path, or URL to open') }, ['target']),
    handler: async ({ target }) => callUltra('open', { target }),
  },
  {
    name: 'ultra_play_pause',
    description: 'Toggle play/pause in Ultra.',
    inputSchema: S(),
    handler: async () => callUltra('play_pause'),
  },
  {
    name: 'ultra_play',
    description: 'Resume playback of the current item.',
    inputSchema: S(),
    handler: async () => callUltra('play'),
  },
  {
    name: 'ultra_pause',
    description: 'Pause playback.',
    inputSchema: S(),
    handler: async () => callUltra('pause'),
  },
  {
    name: 'ultra_next',
    description: 'Play the next item in the queue.',
    inputSchema: S(),
    handler: async () => callUltra('next'),
  },
  {
    name: 'ultra_prev',
    description: 'Play the previous item (or restart the current one).',
    inputSchema: S(),
    handler: async () => callUltra('prev'),
  },
  {
    name: 'ultra_seek',
    description: 'Jump to an absolute position in seconds.',
    inputSchema: S({ seconds: num('Target position in seconds') }, ['seconds']),
    handler: async ({ seconds }) => callUltra('seek', { seconds: Number(seconds) }),
  },
  {
    name: 'ultra_seek_relative',
    description: 'Seek relative to the current position: positive seconds forward, negative backward.',
    inputSchema: S({ seconds: num('Offset in seconds, e.g. 10 or -10') }, ['seconds']),
    handler: async ({ seconds }) => callUltra('seek_relative', { seconds: Number(seconds) }),
  },
  {
    name: 'ultra_volume',
    description: 'Set the volume (0–130 %). Unmutes if needed.',
    inputSchema: S({ value: num('Volume 0-130') }, ['value']),
    handler: async ({ value }) => callUltra('volume', { value: Number(value) }),
  },
  {
    name: 'ultra_mute',
    description: 'Mute or unmute. Without "mute" toggles the current state.',
    inputSchema: S({ mute: { type: 'boolean', description: 'true = mute, false = unmute; omit to toggle' } }),
    handler: async ({ mute }) => callUltra('mute', mute === undefined ? {} : { mute: !!mute }),
  },
  {
    name: 'ultra_speed',
    description: 'Set playback speed (0.25–4.0).',
    inputSchema: S({ value: num('Speed, e.g. 1.0, 1.25, 2.0') }, ['value']),
    handler: async ({ value }) => callUltra('speed', { value: Number(value) }),
  },
  {
    name: 'ultra_repeat',
    description: 'Set repeat mode: off, all (repeat queue) or one (repeat current item).',
    inputSchema: S({ mode: { type: 'string', enum: ['off', 'all', 'one'] } }, ['mode']),
    handler: async ({ mode }) => callUltra('repeat', { mode }),
  },
  {
    name: 'ultra_shuffle',
    description: 'Turn shuffle on or off.',
    inputSchema: S({ enabled: { type: 'boolean' } }, ['enabled']),
    handler: async ({ enabled }) => callUltra('shuffle', { enabled: !!enabled }),
  },
  {
    name: 'ultra_queue',
    description: 'List the playback queue and the current index.',
    inputSchema: S(),
    handler: async () => callUltra('queue'),
  },
  {
    name: 'ultra_queue_play',
    description: 'Play the queue item at a zero-based index.',
    inputSchema: S({ index: num('Zero-based index in the queue') }, ['index']),
    handler: async ({ index }) => callUltra('queue_play', { index: Number(index) }),
  },
  {
    name: 'ultra_recent',
    description: 'List recently opened items in Ultra (up to 20).',
    inputSchema: S(),
    handler: async () => callUltra('recent'),
  },
  {
    name: 'ultra_home',
    description: 'Stop playback and return to the Ultra home screen.',
    inputSchema: S(),
    handler: async () => callUltra('home'),
  },
  {
    name: 'ultra_show',
    description: 'Bring the Ultra window to the front (restores from tray / minimized).',
    inputSchema: S(),
    handler: async () => callUltra('show'),
  },
  {
    name: 'ultra_screenshot',
    description: 'Save a screenshot of the current video frame.',
    inputSchema: S(),
    handler: async () => callUltra('screenshot'),
  },
  {
    name: 'ultra_transcribe',
    description: 'Start offline speech transcription (TinyASR: en/ru/uk) of a local video/audio file in the background. Without "path" transcribes the currently open local file. Recognized words are shown as live subtitles while it runs; poll ultra_transcribe_status for progress and the cached SRT/TXT result.',
    inputSchema: S({
      path: str('Local media file path (optional; defaults to the current item)'),
      lang: str('Recognition language code (ru, en, uk, ...) or "auto" for automatic detection'),
      paragraphs: { type: 'boolean', description: 'Split long transcripts into paragraphs (default from settings)' },
    }),
    handler: async ({ path, lang, paragraphs }) => {
      const args = {};
      if (path !== undefined && path !== null && String(path).trim() !== '') args.path = String(path);
      if (lang !== undefined && lang !== null && String(lang).trim() !== '') args.lang = String(lang);
      if (paragraphs !== undefined) args.paragraphs = !!paragraphs;
      return callUltra('transcribe', args, 15000);
    },
  },
  {
    name: 'ultra_transcribe_status',
    description: 'Status of the background transcription job: running/percent/stage/detail/words/live preview, and on finish the SRT/TXT cache paths and full text (plus error or cancelled state).',
    inputSchema: S(),
    handler: async () => callUltra('transcribe_status'),
  },
  {
    name: 'ultra_transcribe_cancel',
    description: 'Cancel the running background transcription job.',
    inputSchema: S(),
    handler: async () => callUltra('transcribe_cancel'),
  },
];

const toolMap = new Map(tools.map((t) => [t.name, t]));

function toolListForMcp() {
  return tools.map(({ name, description, inputSchema }) => ({ name, description, inputSchema }));
}

// ---------- JSON-RPC over stdio ----------

const PROTOCOL = '2025-06-18';
const SUPPORTED = ['2025-06-18', '2025-03-26', '2024-11-05'];

function send(msg) {
  process.stdout.write(JSON.stringify(msg) + '\n');
}

function reply(id, result) { send({ jsonrpc: '2.0', id, result }); }
function replyError(id, code, message) { send({ jsonrpc: '2.0', id, error: { code, message } }); }

async function handle(msg) {
  const { id, method, params } = msg;
  if (method === 'initialize') {
    const req = params && params.protocolVersion;
    const version = SUPPORTED.includes(req) ? req : PROTOCOL;
    reply(id, {
      protocolVersion: version,
      capabilities: { tools: {} },
      serverInfo: { name: 'ultra-player', version: '1.0.0' },
      instructions: 'Tools to inspect and control the Ultra media player window on this PC. Call ultra_status first.',
    });
    return;
  }
  if (method === 'notifications/initialized' || method === 'initialized') return;
  if (method === 'ping') { reply(id, {}); return; }
  if (method === 'tools/list') {
    reply(id, { tools: toolListForMcp() });
    return;
  }
  if (method === 'tools/call') {
    const name = params && params.name;
    const args = (params && params.arguments) || {};
    const t = toolMap.get(name);
    if (!t) { replyError(id, -32602, 'Unknown tool: ' + name); return; }
    try {
      const out = await t.handler(args);
      reply(id, { content: [{ type: 'text', text: JSON.stringify(out, null, 2) }], structuredContent: out });
    } catch (e) {
      reply(id, { content: [{ type: 'text', text: 'Error: ' + (e && e.message ? e.message : String(e)) }], isError: true });
    }
    return;
  }
  if (id !== undefined && id !== null) replyError(id, -32601, 'Method not found: ' + method);
}

let pending = 0;
let buffer = '';

function onLine(line) {
  const text = line.trim();
  if (!text) return;
  let msg;
  try { msg = JSON.parse(text); } catch { return; }
  // Requests may arrive without a trailing newline separated only by Content-Length (LSP style) — not expected from MCP clients.
  pending++;
  Promise.resolve(handle(msg)).catch((e) => {
    if (msg && msg.id !== undefined) replyError(msg.id, -32603, e && e.message ? e.message : String(e));
  }).finally(() => { pending--; });
}

process.stdin.setEncoding('utf8');
process.stdin.on('data', (chunk) => {
  buffer += chunk;
  let idx;
  while ((idx = buffer.indexOf('\n')) >= 0) {
    const line = buffer.slice(0, idx);
    buffer = buffer.slice(idx + 1);
    onLine(line);
  }
});
process.stdin.on('end', () => { process.exit(0); });
process.stdin.on('error', () => { process.exit(0); });
