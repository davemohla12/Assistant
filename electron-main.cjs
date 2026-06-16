const { app, BrowserWindow, Menu, ipcMain, screen, desktopCapturer, nativeImage } = require('electron')
const path = require('path')
const fs = require('fs')
const { spawn } = require('child_process')
const readline = require('readline')
const toJSInline = (value) => {
  if (value === null) { return 'null' }
  if (typeof value !== 'object') { return JSON.stringify(value) }
  if (Array.isArray(value)) {
    return `[${value.map(toJSInline).join(', ')}]`
  }
  const pairs = Object.keys(value).map(k => `${k}: ${toJSInline(value[k])}`)
  return `{ ${pairs.join(', ')} }`
}

const isDev = process.env.NODE_ENV === 'development'
const getSettingsPath = () => path.join(app.getPath('userData'), 'window-settings.json')

const showDevTools = false

let win
let swRunnerChild = null
let swRunnerRl = null
let swRunnerQueue = Promise.resolve()

const loadWindowSettings = () => {
  try {
    const data = fs.readFileSync(getSettingsPath(), 'utf8')
    return JSON.parse(data)
  }
  catch {
    return null
  }
}

const saveWindowSettings = () => {
  const bounds = win.getBounds()
  fs.writeFileSync(getSettingsPath(), JSON.stringify(bounds))
}

const createWindow = () => {
  const { width, height } = screen.getPrimaryDisplay().workAreaSize
  const saved = loadWindowSettings()
  const winBounds = saved ? saved : { width: 400, height: height, x: width - 400, y: 0 }
  win = new BrowserWindow({
    x: winBounds.x,
    y: winBounds.y,
    width: winBounds.width,
    height: winBounds.height,
    minWidth: 350,
    minHeight: 500,
    titleBarStyle: 'hidden',
    titleBarOverlay: {
      height: 31,
      symbolColor: 'white',
      color: '#4A4A4A',
    },
    icon: path.join(__dirname, 'public/icon/icon.ico'),
    webPreferences: {
      nodeIntegration: false,
      contextIsolation: true,
      preload: path.join(__dirname, 'electron-preload.cjs')
    }
  })
  win.on('close', saveWindowSettings)
  if (showDevTools) {
    win.webContents.openDevTools()
  }
  if (isDev) {
    win.loadURL('http://localhost:5173')
  }
  else {
    win.loadFile(path.join(__dirname, 'dist/index.html'))
  }
}

const findSolidWorksRunnerExe = () => {
  const candidates = [
    path.join(__dirname, 'bin/Debug/net10.0-windows/SolidWorksRunner.exe')
  ]
  for (let i = 0; i < candidates.length; i++) {
    if (fs.existsSync(candidates[i])) {
      return candidates[i]
    }
  }
  return null
}

const ensureSolidWorksRunner = () => {
  if (swRunnerChild && !swRunnerChild.killed) {
    return
  }
  const exe = findSolidWorksRunnerExe()
  if (!exe) {
    throw new Error('SolidWorksRunner.exe not found. Build solidworks-runner (dotnet build -c Debug).')
  }
  const cwd = path.dirname(exe)
  swRunnerChild = spawn(exe, [], { cwd, stdio: ['pipe', 'pipe', 'pipe'], windowsHide: true })
  swRunnerRl = readline.createInterface({ input: swRunnerChild.stdout })
  swRunnerChild.stderr.on('data', (chunk) => {
    console.error('[SolidWorksRunner]', chunk.toString())
  })
  swRunnerChild.on('exit', () => {
    swRunnerChild = null
    swRunnerRl = null
  })
}

const invokeSolidWorksRunner = (payload) => {
  return new Promise((resolve, reject) => {
    try {
      ensureSolidWorksRunner()
    }
    catch (e) {
      reject(e)
      return
    }
    const line = JSON.stringify({
      command: payload.name,
      input: payload.input && typeof payload.input === 'object' ? payload.input : {}
    }) + '\n'
    swRunnerChild.stdin.write(line)
    swRunnerRl.once('line', (responseLine) => {
      try {
        resolve(JSON.parse(responseLine))
      }
      catch (e) {
        reject(new Error(`Invalid runner JSON: ${responseLine}`))
      }
    })
  })
}

const runSolidWorksCommandQueued = (payload) => {
  const run = () => invokeSolidWorksRunner(payload)
  const next = swRunnerQueue.then(run, run)
  swRunnerQueue = next.catch(() => {})
  return next
}

ipcMain.on('window-minimize', () => win.minimize())

ipcMain.on('window-close', () => win.close())

ipcMain.handle('capture-window', async () => {
  const maxDim = 1280

  const sources = await desktopCapturer.getSources({
    types: ['window'],
    thumbnailSize: { width: 1920, height: 1080 }
  })

  const swSource = sources.find(s =>
    s.name && s.name.toLowerCase().includes('solidworks') &&
    !s.name.toLowerCase().includes('zenguider')
  )

  if (!swSource) {
    return { minimized: true }
  }

  let img = swSource.thumbnail
  const size = img.getSize()

  if (size.width < 10 || size.height < 10) {
    return { minimized: true }
  }

  let w = size.width
  let h = size.height
  if (w > maxDim || h > maxDim) {
    const scale = Math.min(maxDim / w, maxDim / h)
    w = Math.max(1, Math.round(w * scale))
    h = Math.max(1, Math.round(h * scale))
    img = img.resize({ width: w, height: h })
  }

  const outSize = img.getSize()
  return {
    data: img.toJPEG(82).toString('base64'),
    width: outSize.width,
    height: outSize.height,
    mediaType: 'image/jpeg'
  }
})

ipcMain.handle('solidworks-command', async (_event, payload) => {
  if (!payload || typeof payload.name !== 'string') {
    return { ok: false, error: 'invalid_payload' }
  }
  const input = payload.input
  if (input !== undefined && (input === null || typeof input !== 'object' || Array.isArray(input))) {
    return { ok: false, error: 'invalid_input' }
  }
  try {
    return await runSolidWorksCommandQueued(payload)
  }
  catch (error) {
    return { ok: false, error: 'runner_failed', message: error.message }
  }
})

const GREEN = '\x1b[32m'
const RED = '\x1b[31m'
const BOLD = '\x1b[1m'
const RESET = '\x1b[0m'

ipcMain.on('agent-activity-log', (_event, payload) => {
  if (!payload || typeof payload !== 'object') {
    return
  }
  if (payload.type === 'turn_start') {
    console.log('')
    console.log(`${BOLD}Prompt:${RESET}`)
    console.log(String(payload.prompt ?? ''))
    return
  }
  if (payload.type === 'response_start') {
    console.log('')
    console.log(`${BOLD}Response:${RESET}`)
    return
  }
  if (payload.type === 'response_text') {
    console.log(String(payload.text ?? ''))
    return
  }
  if (payload.type === 'stream_issue') {
    console.log('[stream_issue]', String(payload.issue ?? ''), {
      stopReason: payload.stopReason,
      textDeltaChars: payload.textDeltaChars,
      thinkingDeltaChars: payload.thinkingDeltaChars,
      parseErrorCount: payload.parseErrorCount,
      hadToolUseStart: payload.hadToolUseStart,
      sawMessageStop: payload.sawMessageStop
    })
    return
  }
  if (payload.type === 'api_error') {
    const st = payload.status != null ? String(payload.status) : 'error'
    console.log('[api_error]', st, 'failed')
    const msg = payload.message != null ? String(payload.message) : ''
    if (msg !== '') {
      console.log(msg.length > 600 ? `${msg.slice(0, 600)}…` : msg)
    }
    return
  }
  if (payload.type === 'tool_batch') {
    return
  }
  if (payload.type === 'tool') {
    const cmd = String(payload.command ?? '')
    const params = payload.params !== undefined ? toJSInline(payload.params) : '{}'
    const color = payload.ok ? GREEN : RED
    console.log('')
    console.log(`${color}${cmd} (${params})${RESET}`)
    console.log(`${color}${payload.ok ? 'succeeded' : 'failed'}${RESET}`)
    if (!payload.ok) {
      const err = payload.error != null ? String(payload.error) : ''
      if (err !== '') {
        console.log(`${RED}${err}${RESET}`)
      }
    }
    console.log('')
    return
  }
  if (payload.type === 'turn_end') {
    const succeeded = payload.toolsSucceeded != null ? Number(payload.toolsSucceeded) : 0
    const failed = payload.toolsFailed != null ? Number(payload.toolsFailed) : 0
    console.log('')
    console.log(`${BOLD}Results:${RESET}`)
    console.log(`${GREEN}Tools Succeeded: ${succeeded}${RESET}`)
    console.log(`${RED}Tools Failed: ${failed}${RESET}`)
    return
  }
})

app.whenReady().then(() => {
  Menu.setApplicationMenu(null)
  createWindow()
})

app.on('window-all-closed', () => {
  if (process.platform !== 'darwin') {
    app.quit()
  }
})

app.on('before-quit', () => {
  if (swRunnerChild && !swRunnerChild.killed) {
    swRunnerChild.kill()
  }
})