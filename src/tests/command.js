import { spawn } from 'child_process'
import * as fs from 'fs'
import * as path from 'path'
import { fileURLToPath } from 'url'

const __dirname = path.dirname(fileURLToPath(import.meta.url))

const runnerExe = path.resolve(__dirname, '../../bin/Debug/net10.0-windows/SolidWorksRunner.exe')

// ── Edit this array to run one or more commands in sequence ──────────────────

const commands = [
  { command: 'selectFace', params: { featureName: 'Boss-Extrude1', faceIndex: 1 } },
  { command: 'newSketchOnSelectedFace', params: {} }
]
// ─────────────────────────────────────────────────────────────────────────────

if (!fs.existsSync(runnerExe)) {
  console.error(`Runner not found: ${runnerExe}`)
  process.exit(1)
}

const runner = spawn(runnerExe, [], { stdio: ['pipe', 'pipe', 'pipe'] })
runner.stderr.on('data', d => process.stderr.write(d))

let buffer = ''
let index = 0

const timeout = setTimeout(() => {
  console.error('Timed out after 15s')
  runner.kill()
  process.exit(1)
}, 15000)

const sendNext = () => {
  const entry = commands[index]
  const payload = JSON.stringify({ command: entry.command, input: entry.params })
  runner.stdin.write(payload + '\n')
}

const toJS = (value, indent = 0) => {
  if (value === null) { return 'null' }
  if (typeof value !== 'object') { return JSON.stringify(value) }
  if (Array.isArray(value)) {
    if (value.length === 0) { return '[]' }
    const pad = '  '.repeat(indent + 1)
    const closePad = '  '.repeat(indent)
    const items = value.map(v => `${pad}${toJS(v, indent + 1)}`)
    return `[\n${items.join(',\n')}\n${closePad}]`
  }
  const keys = Object.keys(value)
  if (keys.length === 0) { return '{}' }
  const pad = '  '.repeat(indent + 1)
  const closePad = '  '.repeat(indent)
  const pairs = keys.map(k => `${pad}${k}: ${toJS(value[k], indent + 1)}`)
  return `{\n${pairs.join(',\n')}\n${closePad}}`
}

const toJSInline = (value) => {
  if (value === null) { return 'null' }
  if (typeof value !== 'object') { return JSON.stringify(value) }
  if (Array.isArray(value)) {
    return `[${value.map(toJSInline).join(', ')}]`
  }
  const pairs = Object.keys(value).map(k => `${k}: ${toJSInline(value[k])}`)
  return `{ ${pairs.join(', ')} }`
}

runner.stdout.on('data', chunk => {
  buffer += chunk.toString()
  let newline = buffer.indexOf('\n')
  while (newline !== -1) {
    const raw = buffer.slice(0, newline)
    buffer = buffer.slice(newline + 1)
    const entry = commands[index]
    try {
      const result = JSON.parse(raw)
      const succeeded = result.ok === true
      const status = succeeded ? 'succeeded' : 'failed'
      const callLine = `${entry.command}(${toJSInline(entry.params)})`
      console.log([callLine, status, toJS(result)].join('\n'))
    }
    catch {
      console.log(raw)
    }
    index++
    if (index >= commands.length) {
      clearTimeout(timeout)
      runner.kill()
      return
    }
    sendNext()
    newline = buffer.indexOf('\n')
  }
})

sendNext()
