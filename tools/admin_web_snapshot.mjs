// The harness of tools/admin_web_snapshot.py (read its header first): bundles a patched copy of the admin web's src/ with the web's own
// esbuild, then draws the shell on the server and writes the snapshot.
//
//     node tools/admin_web_snapshot.mjs <patched src dir> <web dir> <out file>
//
// The bundle is CommonJS for Node: React's server renderer needs Node's built-ins. Style sheets are dropped (a drawing is markup).
// Before anything of the panel is evaluated, the shim freezes the clock, seeds Math.random, and gives the few browser globals the
// panel reads while it draws (the theme on <html>, what a page stored, the page's address, a media query that matches nothing; window is the global object).

import { createRequire } from 'node:module'
import fs from 'node:fs'
import path from 'node:path'

const [src, web, out] = process.argv.slice(2)
if (!src || !web || !out) {
  console.error('usage: node admin_web_snapshot.mjs <patched src dir> <web dir> <out file>')
  process.exit(2)
}

const SHIM = `
const FIXED = Date.parse('2026-12-15T05:00:00.000Z')
const RealDate = Date
class FrozenDate extends RealDate {
  constructor(...args) {
    if (args.length === 0) super(FIXED)
    else super(...args)
  }
  static now() {
    return FIXED
  }
}
globalThis.Date = FrozenDate
let seed = 1
Math.random = () => {
  seed = (seed + 0x6d2b79f5) | 0
  let t = Math.imul(seed ^ (seed >>> 15), 1 | seed)
  t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t
  return ((t ^ (t >>> 14)) >>> 0) / 4294967296
}
globalThis.__snapshotReseed = () => {
  seed = 1
}
const element = {
  getAttribute: () => null,
  setAttribute: () => undefined,
  removeAttribute: () => undefined,
  classList: { add: () => undefined, remove: () => undefined, toggle: () => false, contains: () => false },
}
globalThis.document = {
  documentElement: element,
  cookie: '',
  addEventListener: () => undefined,
  removeEventListener: () => undefined,
}
globalThis.localStorage = { getItem: () => null, setItem: () => undefined, removeItem: () => undefined }
globalThis.location = { origin: 'https://admin.example', href: 'https://admin.example/', pathname: '/', search: '', hash: '' }
globalThis.matchMedia = () => ({ matches: false, addEventListener: () => undefined, removeEventListener: () => undefined })
globalThis.window = globalThis
`

const ENTRY = `
import './__snapshot_shim'
import { renderToStaticMarkup } from 'react-dom/server'
import { CONTROL, NAV, Shell } from './App'

const USER = { username: 'snapshot', displayName: 'Snapshot', isSuperadmin: true }

export function snapshot(): string {
  const lines: string[] = ['# W1 menu']
  for (const item of NAV) lines.push(\`nav | \${item.group} | \${item.view} | \${item.label} | \${item.icon}\`)
  for (const item of CONTROL) lines.push(\`control | \${item.view} | \${item.label} | \${item.icon} | \${item.portalGame ?? '-'}\`)
  const views = [...new Set([...NAV.map((item) => item.view), ...CONTROL.map((item) => item.view)])]
  for (const portal of [[], [2100]]) {
    for (const view of views) {
      ;(globalThis as any).__SNAPSHOT_VIEW__ = view
      ;(globalThis as any).__SNAPSHOT_PORTAL_GAMES__ = portal
      ;(globalThis as any).__snapshotReseed()
      const html = renderToStaticMarkup(<Shell user={USER} onSignedOut={() => undefined} />)
      lines.push(\`# W2 portal [\${portal.join(',')}] view \${view}\`)
      lines.push(...html.replace(/></g, '>\\n<').split('\\n'))
    }
  }
  return lines.join('\\n') + '\\n'
}
`

fs.writeFileSync(path.join(src, '__snapshot_shim.js'), SHIM)
fs.writeFileSync(path.join(src, '__snapshot_entry.tsx'), ENTRY)
const require = createRequire(path.join(web, 'package.json'))
const esbuild = require('esbuild')
const bundle = path.join(path.dirname(src), 'snapshot.cjs')
await esbuild.build({
  entryPoints: [path.join(src, '__snapshot_entry.tsx')],
  bundle: true,
  platform: 'node',
  format: 'cjs',
  outfile: bundle,
  nodePaths: [path.join(web, 'node_modules')],
  loader: { '.css': 'empty' },
  jsx: 'automatic',
  define: { 'process.env.NODE_ENV': '"production"' },
  keepNames: true,
  logLevel: 'warning',
})
const { snapshot } = createRequire(import.meta.url)(bundle)
fs.writeFileSync(out, snapshot())
