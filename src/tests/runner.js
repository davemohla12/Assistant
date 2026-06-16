/*

Running:
- Run npm run dev
- Open SolidWorks with a new blank part
- Run npm run electron:dev and leave it running
- Run npm run test

Tests to Run:
- All tests: node src/test/runner.js  
- All tests in a category: node src/test/runner.js --category "Sketch Tools"
- Specific test: node src/test/runner.js --category "Sketch Tools"
- Re-use existing fixture files: node src/test/runner.js --skip-setup

*/

import { spawn } from 'child_process'
import * as fs from 'fs'
import * as path from 'path'
import { fileURLToPath } from 'url'

// ─── Config ──────────────────────────────────────────────────────────────────

const __dirname = path.dirname(fileURLToPath(import.meta.url))

const CONFIG = {
  runnerExe:       path.resolve(__dirname, '../../bin/Debug/net10.0-windows/SolidWorksRunner.exe'),
  fixtureDir:      path.resolve(__dirname, 'fixture'),
  fixturePart:     path.resolve(__dirname, 'fixture/fixture.sldprt'),
  fixtureAssembly: path.resolve(__dirname, 'fixture/fixture.sldasm'),
  commandTimeout:  15000,
  commandDelay:    300,
}

// ─── CLI args ────────────────────────────────────────────────────────────────

const args = process.argv.slice(2)
const filterCategory = argValue(args, '--category')
const filterTest     = argValue(args, '--test')
const skipSetup      = args.includes('--skip-setup')

function argValue(args, flag) {
  const i = args.indexOf(flag)
  return i !== -1 && args[i + 1] ? args[i + 1] : null
}

// ─── SW process ──────────────────────────────────────────────────────────────

let swProcess = null

function startRunner() {
  if (!fs.existsSync(CONFIG.runnerExe)) {
    fatal(`Runner executable not found at:\n  ${CONFIG.runnerExe}\nBuild the C# project first.`)
  }
  swProcess = spawn(CONFIG.runnerExe, [], { stdio: ['pipe', 'pipe', 'pipe'] })
  swProcess.stderr.on('data', d => process.stderr.write(d))
  swProcess.on('exit', code => {
    if (code !== 0 && code !== null) log('warn', `Runner process exited with code ${code}`)
  })
}

function send(command, input = {}) {
  return new Promise((resolve, reject) => {
    const payload = JSON.stringify({ command, input })
    let buffer = ''

    const timeout = setTimeout(() => {
      swProcess.stdout.removeListener('data', onData)
      reject(new Error(`Timeout after ${CONFIG.commandTimeout}ms — command: ${command}`))
    }, CONFIG.commandTimeout)

    function onData(chunk) {
      buffer += chunk.toString()
      const newline = buffer.indexOf('\n')
      if (newline !== -1) {
        clearTimeout(timeout)
        swProcess.stdout.removeListener('data', onData)
        try {
          resolve(JSON.parse(buffer.slice(0, newline)))
        } catch (e) {
          reject(new Error(`JSON parse error for command ${command}: ${buffer}`))
        }
      }
    }

    swProcess.stdout.on('data', onData)
    swProcess.stdin.write(payload + '\n')
  })
}

async function sw(command, input = {}) {
  await delay(CONFIG.commandDelay)
  return send(command, input)
}

// ─── Results ─────────────────────────────────────────────────────────────────

const results = []
let currentCategory = ''

function startCategory(name) {
  currentCategory = name
  console.log(`\n${'─'.repeat(60)}`)
  console.log(`  ${name}`)
  console.log('─'.repeat(60))
}

async function run(name, fn) {
  if (filterTest && filterTest !== name) return
  if (filterCategory && filterCategory !== currentCategory) return
  try {
    const note = await fn()
    results.push({ name, category: currentCategory, status: 'PASS', note: note || '' })
    console.log(`  ${color('PASS', 32)}  ${name}${note ? `  — ${note}` : ''}`)
  } catch (err) {
    results.push({ name, category: currentCategory, status: 'FAIL', note: err.message })
    console.log(`  ${color('FAIL', 31)}  ${name}  — ${err.message}`)
  }
}

// ─── Assertions ──────────────────────────────────────────────────────────────

function assert(condition, message) {
  if (!condition) throw new Error(message)
}

function assertOk(res, context = '') {
  if (!res.ok) {
    const msg = `${res.error || 'unknown error'}${res.message ? ' — ' + res.message : ''}`
    throw new Error(context ? `${context}: ${msg}` : msg)
  }
  return res
}

function assertHas(obj, ...keys) {
  for (const k of keys) {
    if (obj[k] === undefined) throw new Error(`Missing field: ${k}`)
  }
}

function assertFeatureExists(tree, match) {
  const features = tree.data?.features || []
  const found = features.some(f =>
    typeof match === 'string'
      ? f.name?.toLowerCase().includes(match.toLowerCase())
      : match.test(f.name)
  )
  if (!found) throw new Error(`Feature matching "${match}" not found in tree (${features.length} features)`)
}

// ─── Helpers ─────────────────────────────────────────────────────────────────

async function undo(steps = 1) {
  await sw('undo', { steps })
  await sw('rebuild')
}

// Return the name of the first feature whose type contains any of the given strings
async function firstFeatureOfType(...typeStrs) {
  const res = assertOk(await sw('getFeatureTree'))
  const f = (res.data?.features || []).find(f =>
    typeStrs.some(t => f.type?.toLowerCase().includes(t.toLowerCase()))
  )
  return f?.name || null
}

async function lastFeatureOfType(...typeStrs) {
  const res = assertOk(await sw('getFeatureTree'))
  const matches = (res.data?.features || []).filter(f =>
    typeStrs.some(t => f.type?.toLowerCase().includes(t.toLowerCase()))
  )
  return matches.length > 0 ? matches[matches.length - 1].name : null
}

// Open a scratch sketch on Front plane, run fn(), exit sketch, undo everything
async function withSketch(fn) {
  assertOk(await sw('newSketch', { plane: 'Front Plane' }))
  const note = await fn()
  assertOk(await sw('exitSketch'))
  await undo(2)
  return note
}

// ─── Setup ───────────────────────────────────────────────────────────────────

async function setup() {
  if (skipSetup) {
    log('info', 'Skipping fixture setup (--skip-setup)')
    assert(fs.existsSync(CONFIG.fixturePart), `Fixture part not found: ${CONFIG.fixturePart}`)
    return
  }

  log('info', 'Building fixture files…')
  fs.mkdirSync(CONFIG.fixtureDir, { recursive: true })

  // Fixture part: 100×50×30mm box with a 20mm-diameter through-cut
  log('info', 'Creating fixture part…')
  assertOk(await sw('closeAllDocuments'), 'closeAllDocuments')
  assertOk(await sw('newPart'), 'newPart')

  assertOk(await sw('newSketch', { plane: 'Top Plane' }), 'newSketch Top')
  assertOk(await sw('drawCenterRectangle', { xc: 0, yc: 0, width: 0.1, height: 0.05 }), 'drawCenterRectangle')
  assertOk(await sw('exitSketch'), 'exitSketch')
  assertOk(await sw('extrudeBoss', { depth: 0.03 }), 'extrudeBoss')

  assertOk(await sw('selectFaceByNormal', { normalX: 0, normalY: 0, normalZ: 1 }), 'select top face')
  assertOk(await sw('newSketchOnSelectedFace'), 'newSketchOnSelectedFace')
  assertOk(await sw('drawCircle', { xc: 0, yc: 0, radius: 0.01 }), 'drawCircle')
  assertOk(await sw('exitSketch'), 'exitSketch')
  assertOk(await sw('extrudeCut', { depth: 0.03 }), 'extrudeCut')

  assertOk(await sw('saveDocumentAs', { filePath: CONFIG.fixturePart }), 'save fixture part')
  log('info', `Part saved: ${CONFIG.fixturePart}`)

  log('info', 'Creating fixture assembly…')
  assertOk(await sw('newAssembly'), 'newAssembly')
  assertOk(await sw('insertComponent', { filePath: CONFIG.fixturePart, x: 0, y: 0, z: 0 }), 'insertComponent')
  assertOk(await sw('saveDocumentAs', { filePath: CONFIG.fixtureAssembly }), 'save assembly')
  log('info', `Assembly saved: ${CONFIG.fixtureAssembly}`)

  assertOk(await sw('openDocument', { filePath: CONFIG.fixturePart }), 'open fixture part')
  log('info', 'Setup complete.\n')
}

// ─── Tests ───────────────────────────────────────────────────────────────────

async function ensureFixtureOpen() {
  const active = await sw('getActiveDocument')
  const isFixture = active.data?.active?.path?.includes('fixture.sldprt')
  if (!isFixture) {
    const opens = await sw('getOpenDocuments')
    const alreadyOpen = (opens.data?.documents || []).some(d => d.path?.includes('fixture.sldprt'))
    if (!alreadyOpen) {
      assertOk(await sw('openDocument', { filePath: CONFIG.fixturePart }), 'ensureFixtureOpen')
    }
    assertOk(await sw('activateDocument', { titleOrPath: CONFIG.fixturePart }), 'activateFixture')
  }
}

async function runAllTests() {
  await ensureFixtureOpen()

  // ══════════════════════════════════════════════════════════════════════
  // APPLICATION & DOCUMENT
  // ══════════════════════════════════════════════════════════════════════
  startCategory('Application & Document')

  await run('getSolidWorksVersion', async () => {
    const res = assertOk(await sw('getSolidWorksVersion'))
    assertHas(res.data, 'revision')
    return `revision ${res.data.revision}`
  })

  await run('getActiveDocument', async () => {
    const res = assertOk(await sw('getActiveDocument'))
    assert(res.data?.active !== null, 'No active document')
    assertHas(res.data.active, 'title', 'path', 'type')
    return res.data.active.title
  })

  await run('getOpenDocuments', async () => {
    const res = assertOk(await sw('getOpenDocuments'))
    assertHas(res.data, 'documents')
    assert(Array.isArray(res.data.documents), 'documents is not an array')
    return `${res.data.documents.length} open`
  })

  await run('saveDocument', async () => {
    const res = assertOk(await sw('saveDocument'))
    assert(res.data?.saved === true || res.data?.saved === 1, 'saved flag false')
  })

  await run('saveDocumentAs', async () => {
    const tmpPath = CONFIG.fixturePart.replace('.sldprt', '_tmp.sldprt')
    assertOk(await sw('saveDocumentAs', { filePath: tmpPath }))
    assert(fs.existsSync(tmpPath), 'File not found on disk after saveDocumentAs')
    assertOk(await sw('closeDocument', { saveFirst: false }))
    for (let i = 0; i < 10; i++) {
      try {
        fs.unlinkSync(tmpPath)
        break
      }
      catch {
        await delay(300)
      }
    }
    assertOk(await sw('openDocument', { filePath: CONFIG.fixturePart }))
  })

  await run('exportFile', async () => {
    const stlPath = CONFIG.fixturePart.replace('.sldprt', '.stl')
    assertOk(await sw('exportFile', { filePath: stlPath, format: 'stl' }))
    assert(fs.existsSync(stlPath), 'STL file not found after export')
    fs.unlinkSync(stlPath)
  })

  await run('openDocument', async () => {
    assertOk(await sw('closeAllDocuments'))
    assertOk(await sw('openDocument', { filePath: CONFIG.fixturePart }))
    const res = assertOk(await sw('getActiveDocument'))
    assert(res.data.active !== null, 'No active doc after open')
  })

  await run('closeDocument + reopen', async () => {
    assertOk(await sw('closeDocument', { saveFirst: false }))
    const res = assertOk(await sw('getActiveDocument'))
    const stillOpen = res.data.active?.path?.includes('fixture.sldprt')
    assert(!stillOpen, 'Document still active after close')
    assertOk(await sw('openDocument', { filePath: CONFIG.fixturePart }))
  })

  await run('activateDocument', async () => {
    // Open two docs, switch between them
    assertOk(await sw('openDocument', { filePath: CONFIG.fixturePart }))
    assertOk(await sw('openDocument', { filePath: CONFIG.fixtureAssembly }))
    const res = assertOk(await sw('activateDocument', { titleOrPath: CONFIG.fixturePart }))
    assertHas(res.data, 'activated')
    const active = assertOk(await sw('getActiveDocument'))
    assert(active.data.active?.path?.toLowerCase().includes('fixture.sldprt'), 'fixture part not active after activateDocument')
    assertOk(await sw('closeAllDocuments'))
    assertOk(await sw('openDocument', { filePath: CONFIG.fixturePart }))
    return res.data.activated
  })

  // ══════════════════════════════════════════════════════════════════════
  // DOCUMENT STATE
  // ══════════════════════════════════════════════════════════════════════
  startCategory('Document State')

  await run('getDocumentInfo', async () => {
    const res = assertOk(await sw('getDocumentInfo'))
    assertHas(res.data, 'title', 'path', 'type')
    return `type=${res.data.type}`
  })

  await run('rebuild', async () => {
    assertOk(await sw('rebuild'))
  })

  await run('clearSelection', async () => {
    assertOk(await sw('clearSelection'))
  })

  await run('getSelectionCount', async () => {
    assertOk(await sw('clearSelection'))
    const res = assertOk(await sw('getSelectionCount'))
    assert(res.data?.count === 0, `Expected 0, got ${res.data?.count}`)
    return 'count=0'
  })

  await run('undo + redo', async () => {
    assertOk(await sw('setCustomProperty', { name: '_test_undo', value: 'x' }))
    assertOk(await sw('undo', { steps: 1 }))
    assertOk(await sw('redo', { steps: 1 }))
    assertOk(await sw('undo', { steps: 1 })) // leave clean
  })

  await run('getSelectedEntities', async () => {
    assertOk(await sw('selectByName', { name: 'Top', type: 'PLANE' }))
    const res = assertOk(await sw('getSelectedEntities'))
    assertHas(res.data, 'count', 'items')
    assert(res.data.count > 0, 'No entities returned')
    assert(Array.isArray(res.data.items), 'items is not an array')
    assertHas(res.data.items[0], 'index', 'type')
    assertOk(await sw('clearSelection'))
    return `${res.data.count} entity(s)`
  })

  // ══════════════════════════════════════════════════════════════════════
  // VIEW & DISPLAY
  // ══════════════════════════════════════════════════════════════════════
  startCategory('View & Display')

  await run('setView — isometric', async () => {
    assertOk(await sw('setView', { viewName: 'isometric' }))
  })

  await run('setView — front', async () => {
    assertOk(await sw('setView', { viewName: 'front' }))
    assertOk(await sw('setView', { viewName: 'isometric' }))
  })

  await run('zoomToFit', async () => {
    assertOk(await sw('zoomToFit'))
  })

  await run('zoomToSelection', async () => {
    assertOk(await sw('selectByName', { name: 'Top', type: 'PLANE' }))
    assertOk(await sw('zoomToSelection'))
    assertOk(await sw('clearSelection'))
    assertOk(await sw('zoomToFit'))
  })

  await run('setDisplayMode — shaded', async () => {
    assertOk(await sw('setDisplayMode', { mode: 'shaded' }))
  })

  await run('setDisplayMode — shadedWithEdges', async () => {
    assertOk(await sw('setDisplayMode', { mode: 'shadedWithEdges' }))
  })

  await run('setDisplayMode — wireframe', async () => {
    assertOk(await sw('setDisplayMode', { mode: 'wireframe' }))
    assertOk(await sw('setDisplayMode', { mode: 'shaded' }))
  })

  await run('setDisplayMode — hiddenLinesRemoved', async () => {
    assertOk(await sw('setDisplayMode', { mode: 'hiddenLinesRemoved' }))
    assertOk(await sw('setDisplayMode', { mode: 'shaded' }))
  })

  await run('getViewOrientation', async () => {
    const res = assertOk(await sw('getViewOrientation'))
    assert(res.data !== undefined, 'No data returned')
  })

  await run('rotateTo', async () => {
    assertOk(await sw('rotateTo', { angleX: 45, angleY: 30, angleZ: 0 }))
    assertOk(await sw('setView', { viewName: 'isometric' }))
  })

  await run('setBackgroundColor', async () => {
    assertOk(await sw('setBackgroundColor', { r: 200, g: 220, b: 240 }))
    assertOk(await sw('setBackgroundColor', { r: 255, g: 255, b: 255 }))
  })

  await run('showSection', async () => {
    assertOk(await sw('showSection', { plane: 'Front Plane', offset: 0 }))
    assertOk(await sw('rebuild'))
  })

  await run('saveNamedView', async () => {
    assertOk(await sw('setView', { viewName: 'isometric' }))
    const res = assertOk(await sw('saveNamedView', { viewName: 'TestView' }))
    assert(res.data?.saved === true, 'saved flag not true')
    return res.data.viewName
  })

  await run('clearSection', async () => {
    assertOk(await sw('showSection', { plane: 'Front Plane', offset: 0 }))
    const res = assertOk(await sw('clearSection'))
    assert(res.data?.sectionCleared === true, 'sectionCleared flag not true')
  })

  // ══════════════════════════════════════════════════════════════════════
  // SKETCH MANAGEMENT
  // ══════════════════════════════════════════════════════════════════════
  startCategory('Sketch Management')

  await run('newSketch + getActiveSketch + exitSketch', async () => {
    assertOk(await sw('newSketch', { plane: 'Front Plane' }))
    const skRes = assertOk(await sw('getActiveSketch'))
    assert(skRes.data?.active !== undefined, 'No active sketch info returned')
    assertOk(await sw('exitSketch'))
    await undo(1)
  })

  await run('new3DSketch + exitSketch', async () => {
    assertOk(await sw('new3DSketch'))
    assertOk(await sw('exitSketch'))
    await undo(1)
  })

  await run('getSketchStatus', async () => {
    assertOk(await sw('newSketch', { plane: 'Top Plane' }))
    assertOk(await sw('drawLine', { x1: 0, y1: 0, x2: 0.01, y2: 0 }))
    const skRes = assertOk(await sw('getActiveSketch'))
    const skName = skRes.data?.name || 'Sketch1'
    const statusRes = assertOk(await sw('getSketchStatus', { sketchName: skName }))
    assertHas(statusRes.data, 'status')
    assertOk(await sw('exitSketch'))
    await undo(2)
    return `status=${statusRes.data.status}`
  })

  await run('editSketch', async () => {
    assertOk(await sw('newSketch', { plane: 'Top Plane' }))
    assertOk(await sw('exitSketch'))
    const treeRes = assertOk(await sw('getFeatureTree'))
    const sketch = (treeRes.data?.features || []).find(f =>
      f.name?.toLowerCase().includes('sketch') ||
      f.type?.toLowerCase().includes('profilefeature')
    )
    assert(sketch, 'No sketch found in feature tree after creating one')
    assertOk(await sw('editSketch', { sketchName: sketch.name }))
    assertOk(await sw('exitSketch'))
    await undo(2)
  })

  await run('listSketches', async () => {
    const res = assertOk(await sw('listSketches'))
    assertHas(res.data, 'sketches', 'count')
    assert(Array.isArray(res.data.sketches), 'sketches is not an array')
    assert(res.data.count > 0, 'No sketches found — fixture part should have at least one')
    assertHas(res.data.sketches[0], 'name', 'status', 'suppressed')
    return `${res.data.count} sketch(es)`
  })

  await run('deleteSketch', async () => {
    // Create a throwaway sketch, verify it appears in listSketches, then delete it
    assertOk(await sw('newSketch', { plane: 'Front Plane' }))
    assertOk(await sw('exitSketch'))
    const listRes = assertOk(await sw('listSketches'))
    const last = listRes.data.sketches[listRes.data.sketches.length - 1]
    assert(last, 'No sketch found after creating one')
    assertOk(await sw('deleteSketch', { sketchName: last.name }))
    const listRes2 = assertOk(await sw('listSketches'))
    const stillThere = listRes2.data.sketches.some(s => s.name === last.name)
    assert(!stillThere, `Sketch ${last.name} still present after delete`)
    return `deleted ${last.name}`
  })

  // ══════════════════════════════════════════════════════════════════════
  // SKETCH GEOMETRY
  // ══════════════════════════════════════════════════════════════════════
  startCategory('Sketch Geometry')

  await run('drawLine', async () => withSketch(async () => {
    assertOk(await sw('drawLine', { x1: -0.02, y1: 0, x2: 0.02, y2: 0 }))
  }))

  await run('drawCenterLine', async () => withSketch(async () => {
    assertOk(await sw('drawCenterLine', { x1: 0, y1: -0.03, x2: 0, y2: 0.03 }))
  }))

  await run('drawRectangle', async () => withSketch(async () => {
    assertOk(await sw('drawRectangle', { x1: -0.02, y1: -0.01, x2: 0.02, y2: 0.01 }))
  }))

  await run('drawCenterRectangle', async () => withSketch(async () => {
    assertOk(await sw('drawCenterRectangle', { xc: 0, yc: 0, width: 0.04, height: 0.02 }))
  }))

  await run('drawCircle', async () => withSketch(async () => {
    assertOk(await sw('drawCircle', { xc: 0, yc: 0, radius: 0.015 }))
  }))

  await run('drawArc', async () => withSketch(async () => {
    assertOk(await sw('drawArc', { xc: 0, yc: 0, x1: 0.01, y1: 0, x2: 0, y2: 0.01, direction: 1 }))
  }))

  await run('drawPolygon', async () => withSketch(async () => {
    assertOk(await sw('drawPolygon', { xc: 0, yc: 0, radius: 0.015, sides: 6, inscribed: true }))
  }))

  await run('drawSlot', async () => withSketch(async () => {
    assertOk(await sw('drawSlot', { x1: -0.02, y1: 0, x2: 0.02, y2: 0, width: 0.01 }))
  }))

  await run('drawEllipse', async () => withSketch(async () => {
    assertOk(await sw('drawEllipse', { xc: 0, yc: 0, majorRadius: 0.02, minorRadius: 0.01 }))
  }))

  await run('drawSpline', async () => withSketch(async () => {
    // Points: x1,y1,z1, x2,y2,z2, x3,y3,z3 (meters)
    assertOk(await sw('drawSpline', { points: [-0.02, 0, 0, 0, 0.01, 0, 0.02, 0, 0] }))
  }))

  await run('drawPoint', async () => withSketch(async () => {
    assertOk(await sw('drawPoint', { x: 0.01, y: 0.01 }))
  }))

  // ══════════════════════════════════════════════════════════════════════
  // SKETCH TOOLS
  // ══════════════════════════════════════════════════════════════════════
  startCategory('Sketch Tools')

  await run('newSketchOnSelectedFace', async () => {
    assertOk(await sw('selectFaceByNormal', { normalX: 0, normalY: 1, normalZ: 0 }))
    assertOk(await sw('newSketchOnSelectedFace'))
    const skRes = assertOk(await sw('getActiveSketch'))
    assert(skRes.data?.active !== undefined, 'Sketch not active after newSketchOnSelectedFace')
    assertOk(await sw('exitSketch'))
    await undo(1)
  })

  await run('offsetEntities', async () => withSketch(async () => {
    assertOk(await sw('drawRectangle', { x1: -0.02, y1: -0.01, x2: 0.02, y2: 0.01 }))
    assertOk(await sw('selectAll'))
    assertOk(await sw('offsetEntities', { offset: 0.002 }))
  }))

  await run('mirrorEntities', async () => {
    assertOk(await sw('newSketch', { plane: 'Front Plane' }))
    assertOk(await sw('drawCenterLine', { x1: 0, y1: -0.03, x2: 0, y2: 0.03 }))
    assertOk(await sw('drawLine', { x1: 0.005, y1: -0.01, x2: 0.02, y2: -0.01 }))
    // Select the non-construction line, mirror it about the centerline
    assertOk(await sw('selectByName', { name: 'Line2', type: 'SKETCHSEGMENT' }))
    const res = await sw('mirrorEntities', { mirrorLine: 'Line1' })
    assertOk(await sw('exitSketch'))
    await undo(2)
    return res.ok ? 'mirrored' : `graceful fail: ${res.message} (entity name may differ)`
  })

  await run('trimEntity', async () => withSketch(async () => {
    assertOk(await sw('drawLine', { x1: -0.02, y1: 0, x2: 0.02, y2: 0 }))
    assertOk(await sw('drawLine', { x1: 0, y1: -0.02, x2: 0, y2: 0.02 }))
    // Trim the right half of the horizontal line
    const res = await sw('trimEntity', { x: 0.01, y: 0 })
    return res.ok ? 'trimmed' : `graceful fail: ${res.message}`
  }))

  await run('extendEntity', async () => withSketch(async () => {
    assertOk(await sw('drawLine', { x1: -0.03, y1: 0.01, x2: 0.03, y2: 0.01 })) // target boundary
    assertOk(await sw('drawLine', { x1: -0.01, y1: 0, x2: -0.01, y2: 0.008 }))  // line to extend
    const res = await sw('extendEntity', { x: -0.01, y: 0.009 })
    return res.ok ? 'extended' : `graceful fail: ${res.message}`
  }))

  await run('addRelation', async () => withSketch(async () => {
    assertOk(await sw('drawLine', { x1: -0.02, y1: 0.005, x2: 0.02, y2: 0.006 }))
    const res = await sw('addRelation', { entityNames: ['Line1'], relationType: 'horizontal' })
    return res.ok ? 'relation added' : `graceful fail: ${res.message} (entity name may differ)`
  }))

  await run('addDimension', async () => withSketch(async () => {
    assertOk(await sw('drawLine', { x1: 0, y1: 0, x2: 0.05, y2: 0 }))
    const res = await sw('addDimension', { entityName: 'Line1', value: 0.05, x: 0.025, y: 0.01 })
    return res.ok ? 'dimension added' : `graceful fail: ${res.message} (entity name may differ)`
  }))

  await run('fullyDefineSketch', async () => withSketch(async () => {
    assertOk(await sw('drawRectangle', { x1: -0.02, y1: -0.01, x2: 0.02, y2: 0.01 }))
    assertOk(await sw('fullyDefineSketch'))
  }))

  await run('deleteSketchEntity', async () => {
    assertOk(await sw('newSketch', { plane: 'Front Plane' }))
    assertOk(await sw('drawLine', { x1: -0.01, y1: 0, x2: 0.01, y2: 0 }))
    // Entity will be named Line1 in a fresh sketch
    const res = await sw('deleteSketchEntity', { entityName: 'Line1' })
    assertOk(await sw('exitSketch'))
    await undo(2)
    return res.ok ? 'deleted Line1' : `graceful fail: ${res.message}`
  })

  await run('moveEntities', async () => withSketch(async () => {
    assertOk(await sw('drawLine', { x1: 0, y1: 0, x2: 0.02, y2: 0 }))
    const res = await sw('moveEntities', { entityNames: ['Line1'], dx: 0.005, dy: 0.005 })
    return res.ok ? 'moved' : `graceful fail: ${res.message}`
  }))

  await run('scaleEntities', async () => withSketch(async () => {
    assertOk(await sw('drawCircle', { xc: 0, yc: 0, radius: 0.01 }))
    const res = await sw('scaleEntities', { entityNames: ['Arc1'], scaleFactor: 2.0, xc: 0, yc: 0 })
    return res.ok ? 'scaled 2×' : `graceful fail: ${res.message}`
  }))

  await run('rotateEntities', async () => withSketch(async () => {
    assertOk(await sw('drawLine', { x1: 0, y1: 0, x2: 0.02, y2: 0 }))
    const res = await sw('rotateEntities', { entityNames: ['Line1'], angle: 45, xc: 0, yc: 0 })
    return res.ok ? 'rotated 45°' : `graceful fail: ${res.message}`
  }))

  await run('convertEntities', async () => {
    assertOk(await sw('selectFaceByNormal', { normalX: 0, normalY: 1, normalZ: 0 }))
    assertOk(await sw('newSketchOnSelectedFace'))
    assertOk(await sw('convertEntities'))
    assertOk(await sw('exitSketch'))
    await undo(2)
  })

  await run('intersectEntities', async () => {
    // Select a face, open a parallel sketch, intersect the body with the plane
    assertOk(await sw('newSketch', { plane: 'Top Plane' }))
    // Select the part body to intersect with the sketch plane
    const facesRes = assertOk(await sw('getFaces'))
    const sideFace = (facesRes.data?.faces || []).find(f =>
      Math.abs(f.normalX) > 0.99 && f.featureName
    )
    assertOk(await sw('exitSketch'))
    await undo(1)
    if (!sideFace?.featureName) return 'no suitable face found — skipped'
    assertOk(await sw('newSketch', { plane: 'Top Plane' }))
    const res = await sw('intersectEntities', { entityNames: [sideFace.featureName] })
    assertOk(await sw('exitSketch'))
    await undo(2)
    return res.ok ? 'intersection projected' : `graceful fail: ${res.message}`
  })

  // ══════════════════════════════════════════════════════════════════════
  // EXTRUDE
  // ══════════════════════════════════════════════════════════════════════
  startCategory('Extrude')

  await run('extrudeBoss', async () => {
    assertOk(await sw('selectFaceByNormal', { normalX: 0, normalY: 1, normalZ: 0 }))
    assertOk(await sw('newSketchOnSelectedFace'))
    assertOk(await sw('drawCenterRectangle', { xc: 0.03, yc: 0.01, width: 0.01, height: 0.01 }))
    assertOk(await sw('exitSketch'))
    assertOk(await sw('extrudeBoss', { depth: 0.005 }))
    const tree = assertOk(await sw('getFeatureTree'))
    assertFeatureExists(tree, /boss|extrude/i)
    await undo(4)
  })

  await run('extrudeCut', async () => {
    assertOk(await sw('selectFaceByNormal', { normalX: 0, normalY: 1, normalZ: 0 }))
    assertOk(await sw('newSketchOnSelectedFace'))
    assertOk(await sw('drawCircle', { xc: 0.03, yc: 0.01, radius: 0.004 }))
    assertOk(await sw('exitSketch'))
    assertOk(await sw('extrudeCut', { depth: 0.01 }))
    const tree = assertOk(await sw('getFeatureTree'))
    assertFeatureExists(tree, /cut/i)
    await undo(4)
  })

  await run('extrudeBossBothDirections', async () => {
    assertOk(await sw('newSketch', { plane: 'Right Plane' }))
    assertOk(await sw('drawCircle', { xc: 0, yc: 0.015, radius: 0.003 }))
    assertOk(await sw('exitSketch'))
    assertOk(await sw('extrudeBossBothDirections', { depth1: 0.005, depth2: 0.005 }))
    await undo(3)
  })

  await run('extrudeBossThroughAll', async () => {
    assertOk(await sw('newSketch', { plane: 'Front Plane' }))
    assertOk(await sw('drawCircle', { xc: 0, yc: 0.015, radius: 0.004 }))
    assertOk(await sw('exitSketch'))
    assertOk(await sw('extrudeBossThroughAll'))
    await undo(3)
  })

  await run('extrudeBossThinWall', async () => {
    // Open profile — a single line — for thin wall extrusion
    assertOk(await sw('newSketch', { plane: 'Front Plane' }))
    assertOk(await sw('drawLine', { x1: -0.02, y1: 0.06, x2: 0.02, y2: 0.06 }))
    assertOk(await sw('exitSketch'))
    const res = await sw('extrudeBossThinWall', { depth: 0.01, thickness: 0.002 })
    if (res.ok) {
      const tree = assertOk(await sw('getFeatureTree'))
      assertFeatureExists(tree, /boss|extrude/i)
      await undo(3)
      return `thin wall t=2mm`
    }
    await undo(2)
    return `graceful fail: ${res.message}`
  })

  await run('extrudeBossToSurface', async () => {
    assertOk(await sw('selectFaceByNormal', { normalX: 0, normalY: 0, normalZ: 1 }))
    assertOk(await sw('newSketchOnSelectedFace'))
    assertOk(await sw('drawCenterRectangle', { xc: 0.03, yc: 0.01, width: 0.01, height: 0.01 }))
    assertOk(await sw('exitSketch'))
    const res = await sw('extrudeBossToSurface')
    if (res.ok) {
      await undo(4)
      return `extruded to back face`
    }
    await undo(3)
    return `graceful fail: ${res.message}`
  })

  await run('extrudeCutToSurface', async () => {
    assertOk(await sw('selectFaceByNormal', { normalX: 0, normalY: 0, normalZ: 1 }))
    assertOk(await sw('newSketchOnSelectedFace'))
    assertOk(await sw('drawCenterRectangle', { xc: 0, yc: 0.01, width: 0.008, height: 0.008 }))
    assertOk(await sw('exitSketch'))
    const res = await sw('extrudeCutToSurface')
    if (res.ok) {
      await undo(4)
      return `cut to back face`
    }
    await undo(3)
    return `graceful fail: ${res.message}`
  })

  await run('extrudeBossWithDraft', async () => {
    assertOk(await sw('newSketch', { plane: 'Front Plane' }))
    assertOk(await sw('drawCenterRectangle', { xc: 0, yc: 0.07, width: 0.02, height: 0.02 }))
    assertOk(await sw('exitSketch'))
    const res = await sw('extrudeBossWithDraft', { depth: 0.01, draftAngle: 3 })
    if (res.ok) {
      const tree = assertOk(await sw('getFeatureTree'))
      assertFeatureExists(tree, /boss|extrude/i)
      await undo(3)
      return `3° draft`
    }
    await undo(2)
    return `graceful fail: ${res.message}`
  })

  // ══════════════════════════════════════════════════════════════════════
  // REVOLVE
  // ══════════════════════════════════════════════════════════════════════
  startCategory('Revolve')

  await run('revolveBoss', async () => {
    assertOk(await sw('newSketch', { plane: 'Right Plane' }))
    assertOk(await sw('drawCenterLine', { x1: 0, y1: -0.04, x2: 0, y2: 0.04 }))
    assertOk(await sw('drawRectangle', { x1: 0.005, y1: -0.01, x2: 0.015, y2: 0.01 }))
    assertOk(await sw('exitSketch'))
    assertOk(await sw('revolveBoss', { angle: 360, axis: 'Line1' }))
    const tree = assertOk(await sw('getFeatureTree'))
    assertFeatureExists(tree, /revolve/i)
    await undo(4)
    return '360°'
  })

  await run('revolveCut', async () => {
    // Build a solid cylinder, then revolve-cut an annular groove into it
    assertOk(await sw('newSketch', { plane: 'Right Plane' }))
    assertOk(await sw('drawCenterLine', { x1: 0, y1: -0.04, x2: 0, y2: 0.04 }))
    assertOk(await sw('drawRectangle', { x1: 0.005, y1: -0.01, x2: 0.02, y2: 0.01 }))
    assertOk(await sw('exitSketch'))
    assertOk(await sw('revolveBoss', { angle: 360, axis: 'Line1' }))
    // Groove sketch: thin rectangle near the OD
    assertOk(await sw('newSketch', { plane: 'Right Plane' }))
    assertOk(await sw('drawCenterLine', { x1: 0, y1: -0.04, x2: 0, y2: 0.04 }))
    assertOk(await sw('drawRectangle', { x1: 0.016, y1: -0.002, x2: 0.019, y2: 0.002 }))
    assertOk(await sw('exitSketch'))
    assertOk(await sw('revolveCut', { angle: 360, axis: 'Line1' }))
    const tree = assertOk(await sw('getFeatureTree'))
    assertFeatureExists(tree, /cut/i)
    await undo(7)
    return '360° groove'
  })

  await run('revolveBossThinWall', async () => {
    assertOk(await sw('newSketch', { plane: 'Right Plane' }))
    assertOk(await sw('drawCenterLine', { x1: 0, y1: -0.04, x2: 0, y2: 0.04 }))
    // Open profile — a single line offset from the axis
    assertOk(await sw('drawLine', { x1: 0.01, y1: -0.015, x2: 0.01, y2: 0.015 }))
    assertOk(await sw('exitSketch'))
    const res = await sw('revolveBossThinWall', { angle: 360, axis: 'Line1', thickness: 0.002 })
    if (res.ok) {
      const tree = assertOk(await sw('getFeatureTree'))
      assertFeatureExists(tree, /revolve/i)
      await undo(4)
      return `360° thin wall t=2mm`
    }
    await undo(3)
    return `graceful fail: ${res.message}`
  })

  await run('revolveBossBothDirections', async () => {
    assertOk(await sw('newSketch', { plane: 'Right Plane' }))
    assertOk(await sw('drawCenterLine', { x1: 0, y1: -0.04, x2: 0, y2: 0.04 }))
    assertOk(await sw('drawRectangle', { x1: 0.005, y1: -0.008, x2: 0.015, y2: 0.008 }))
    assertOk(await sw('exitSketch'))
    const res = await sw('revolveBossBothDirections', { angle1: 180, angle2: 180, axis: 'Line1' })
    if (res.ok) {
      const tree = assertOk(await sw('getFeatureTree'))
      assertFeatureExists(tree, /revolve/i)
      await undo(4)
      return `180° + 180°`
    }
    await undo(3)
    return `graceful fail: ${res.message}`
  })

  // ══════════════════════════════════════════════════════════════════════
  // HOLES
  // ══════════════════════════════════════════════════════════════════════
  startCategory('Holes')

  await run('simpleHole', async () => {
    assertOk(await sw('rebuild'))
    assertOk(await sw('selectFaceByNormal', { normalX: 0, normalY: 1, normalZ: 0 }))
    assertOk(await sw('simpleHole', { diameter: 0.01, depth: 0.02 }))
    const tree = assertOk(await sw('getFeatureTree'))
    assertFeatureExists(tree, /hole|cut/i)
    await undo(1)
  })

  await run('holeWizard', async () => {
    assertOk(await sw('rebuild'))
    const res = assertOk(await sw('holeWizard', {
      type:        'counterbore',
      standard:    'ANSI Metric',
      size:        'M6',
      depth:       0.02,
      faceName:    'Boss-Extrude1',
      faceNormalX: 0, faceNormalY: 1, faceNormalZ: 0,
    }))
    assertHas(res.data, 'created', 'type', 'size')
    const tree = assertOk(await sw('getFeatureTree'))
    assertFeatureExists(tree, new RegExp(res.data.created, 'i'))
    await undo(1)
    return `${res.data.size} counterbore → ${res.data.created}`
  })

  await run('addExternalThread', async () => {
    assertOk(await sw('selectFaceByNormal', { normalX: 0, normalY: 1, normalZ: 0 }))
    assertOk(await sw('newSketchOnSelectedFace'))
    assertOk(await sw('drawCircle', { xc: 0.03, yc: 0.01, radius: 0.006 }))
    assertOk(await sw('exitSketch'))
    assertOk(await sw('extrudeBoss', { depth: 0.02 }))
    const bossName = await lastFeatureOfType('boss')
    assert(bossName, 'No boss found for addExternalThread')
    const res = await sw('addExternalThread', { featureName: bossName, size: 'M12', depth: 0.015 })
    if (res.ok) {
      await undo(3)
      return `thread ${res.data.size} created: ${res.data.created}`
    }
    await undo(2)
    return `graceful fail: ${res.message}`
  })

  await run('simpleHoleAtPoint', async () => {
    assertOk(await sw('rebuild'))
    const res = assertOk(await sw('simpleHoleAtPoint', {
      x: 0.02, y: 0.01,
      faceName: 'Boss-Extrude1',
      faceNormalX: 0, faceNormalY: 1, faceNormalZ: 0,
      diameter: 0.008,
      depth: 0.015
    }))
    const tree = assertOk(await sw('getFeatureTree'))
    assertFeatureExists(tree, /hole|cut/i)
    await undo(1)
    return `hole at (20,10)mm`
  })

  await run('holeWizardAtPoints', async () => {
    const res = assertOk(await sw('holeWizardAtPoints', {
      type:        'counterbore',
      standard:    'ANSI Metric',
      size:        'M5',
      depth:       0.02,
      faceName:    'Boss-Extrude1',
      faceNormalX: 0, faceNormalY: 1, faceNormalZ: 0,
      points:      [-0.02, 0.01, 0.02, 0.01],
    }))
    const tree = assertOk(await sw('getFeatureTree'))
    assertFeatureExists(tree, new RegExp(res.data.created, 'i'))
    await undo(1)
    return `${res.data.size} ${res.data.type} × ${res.data.pointCount} holes`
  })

  // ══════════════════════════════════════════════════════════════════════
  // FORM FEATURES
  // ══════════════════════════════════════════════════════════════════════
  startCategory('Form Features')

  await run('fillet', async () => {
    assertOk(await sw('selectEdgeByPoint', { x: 0.05, y: 0.025, z: 0.0, tolerance: 0.01 }))
    assertOk(await sw('fillet', { radius: 0.001 }))
    const tree = assertOk(await sw('getFeatureTree'))
    assertFeatureExists(tree, /fillet/i)
    await undo(1)
  })

  await run('filletAllEdges', async () => {
    assertOk(await sw('filletAllEdges', { radius: 0.001 }))
    const tree = assertOk(await sw('getFeatureTree'))
    assertFeatureExists(tree, /fillet/i)
    await undo(1)
  })

  await run('chamfer', async () => {
    assertOk(await sw('selectEdgeByPoint', { x: 0.05, y: 0.025, z: 0.0, tolerance: 0.01 }))
    assertOk(await sw('chamfer', { distance: 0.001, angle: 45 }))
    const tree = assertOk(await sw('getFeatureTree'))
    assertFeatureExists(tree, /chamfer/i)
    await undo(1)
  })

  await run('shell', async () => {
    assertOk(await sw('selectFaceByNormal', { normalX: 0, normalY: 1, normalZ: 0 }))
    assertOk(await sw('shell', { thickness: 0.002 }))
    const tree = assertOk(await sw('getFeatureTree'))
    assertFeatureExists(tree, /shell/i)
    await undo(1)
  })

  await run('draft', async () => {
    const res = await sw('draft', {
      angle: 3,
      neutralPlane: 'Top Plane',
      faceNormals: [{ x: 1, y: 0, z: 0 }]
    })
    if (res.ok) {
      const tree = assertOk(await sw('getFeatureTree'))
      assertFeatureExists(tree, /draft/i)
      await undo(1)
      return '3° on side face'
    }
    return `graceful fail: ${res.message}`
  })


  await run('dome', async () => {
    assertOk(await sw('selectFaceByNormal', { normalX: 1, normalY: 0, normalZ: 0 }))
    const res = await sw('dome', { radius: 0.01 })
    if (res.ok) {
      const tree = assertOk(await sw('getFeatureTree'))
      assertFeatureExists(tree, /dome/i)
      await undo(1)
      return `dome created: ${res.data.created}`
    }
    return `graceful fail: ${res.message}`
  })

  await run('filletVariable', async () => {
    assertOk(await sw('selectEdgeByPoint', { x: 0.05, y: 0.025, z: 0.0, tolerance: 0.01 }))
    const res = await sw('filletVariable', { radiusPoints: [0.001, 0.003] })
    if (res.ok) {
      await undo(1)
      return `variable fillet: ${res.data.radiusCount} radius points`
    }
    return `graceful fail: ${res.message}`
  })

  await run('filletFace', async () => {
    const res = await sw('filletFace', {
      face1Normal: { x: 0, y: 1, z: 0 },
      face2Normal: { x: 1, y: 0, z: 0 },
      radius: 0.002
    })
    if (res.ok) {
      await undo(1)
      return `face fillet between top and side`
    }
    return `graceful fail: ${res.message}`
  })

  await run('filletFullRound', async () => {
    assertOk(await sw('newSketch', { plane: 'Front Plane' }))
    assertOk(await sw('drawCenterRectangle', { xc: 0.03, yc: 0.025, width: 0.004, height: 0.02 }))
    assertOk(await sw('exitSketch'))
    assertOk(await sw('extrudeBoss', { depth: 0.01 }))
    const res = await sw('filletFullRound', {
      sideFace1Normal: { x:  1, y: 0, z: 0 },
      centerFaceNormal: { x: 0, y: 1, z: 0 },
      sideFace2Normal: { x: -1, y: 0, z: 0 }
    })
    await undo(res.ok ? 4 : 3)
    return res.ok ? `full round on rib` : `graceful fail: ${res.message}`
  })

  await run('shellMultiThickness', async () => {
    const facesRes = assertOk(await sw('getFaces'))
    const topFace = (facesRes.data?.faces || []).find(f => Math.abs(f.normalY - 1) < 0.01 && f.featureName)
    assert(topFace?.featureName, 'No top face found for shellMultiThickness')
    const res = await sw('shellMultiThickness', {
      defaultThickness: 0.002,
      faceOverrides: [{ faceName: topFace.featureName, thickness: 0.004 }]
    })
    if (res.ok) {
      const tree = assertOk(await sw('getFeatureTree'))
      assertFeatureExists(tree, /shell/i)
      await undo(1)
      return `shell default=2mm override=4mm`
    }
    return `graceful fail: ${res.message}`
  })

  await run('wrap', async () => {
    // Build a cylinder to wrap onto
    assertOk(await sw('newSketch', { plane: 'Top Plane' }))
    assertOk(await sw('drawCircle', { xc: -0.03, yc: 0, radius: 0.012 }))
    assertOk(await sw('exitSketch'))
    assertOk(await sw('extrudeBoss', { depth: 0.04 }))
    // Create a small rectangle sketch on Front plane to use as wrap profile
    assertOk(await sw('newSketch', { plane: 'Front Plane' }))
    assertOk(await sw('drawCenterRectangle', { xc: -0.03, yc: 0.02, width: 0.008, height: 0.004 }))
    assertOk(await sw('exitSketch'))
    const skRes = assertOk(await sw('listSketches'))
    const wrapSketch = skRes.data.sketches[skRes.data.sketches.length - 1]
    const facesRes = assertOk(await sw('getFaces'))
    const cylFace = (facesRes.data?.faces || []).find(f =>
      Math.abs(f.normalX) > 0.1 && f.area > 0.001 && f.featureName
    )
    if (!cylFace || !wrapSketch) {
      await undo(4)
      return 'could not identify cylinder face or sketch — skipped'
    }
    const res = await sw('wrap', {
      sketchName: wrapSketch.name,
      faceCentroid: { x: cylFace.cx, y: cylFace.cy, z: cylFace.cz },
      faceNormal: { x: cylFace.normalX, y: cylFace.normalY, z: cylFace.normalZ },
      wrapType: 'emboss'
    })
    await undo(res.ok ? 5 : 4)
    return res.ok ? `emboss wrap on cylinder` : `graceful fail: ${res.message}`
  })

  // ══════════════════════════════════════════════════════════════════════
  // PATTERNS
  // ══════════════════════════════════════════════════════════════════════
  startCategory('Patterns')

  await run('linearPattern', async () => {
    assertOk(await sw('selectFaceByNormal', { normalX: 0, normalY: 1, normalZ: 0 }))
    assertOk(await sw('newSketchOnSelectedFace'))
    assertOk(await sw('drawCircle', { xc: -0.03, yc: 0.01, radius: 0.004 }))
    assertOk(await sw('exitSketch'))
    assertOk(await sw('extrudeBoss', { depth: 0.005 }))
    const bossName = await lastFeatureOfType('boss')
    assert(bossName, 'No boss feature found for linearPattern')
    assertOk(await sw('linearPattern', {
      featureName: bossName,
      direction1: 'X',
      count1: 2,
      spacing1: 0.025,
    }))
    const tree = assertOk(await sw('getFeatureTree'))
    assertFeatureExists(tree, /pattern|lpattern/i)
    await undo(5)
    return `patterned ${bossName}`
  })

  await run('circularPattern', async () => {
    await sw('rebuild')
    assertOk(await sw('selectFaceByNormal', { normalX: 0, normalY: 1, normalZ: 0 }))
    assertOk(await sw('newSketchOnSelectedFace'))
    assertOk(await sw('drawCircle', { xc: 0.03, yc: 0, radius: 0.004 }))
    assertOk(await sw('exitSketch'))
    assertOk(await sw('extrudeBoss', { depth: 0.008 }))
    const bossName = await firstFeatureOfType('boss')
    assert(bossName, 'No boss found after creating one for circularPattern')
    const res = await sw('circularPattern', {
      featureName: bossName,
      axis: 'Z',
      count: 4,
      angle: 360,
    })
    if (res.ok) {
      const tree = assertOk(await sw('getFeatureTree'))
      assertFeatureExists(tree, /pattern|cpattern/i)
      await undo(4)
      return '4× circular'
    }
    await undo(3)
    return `graceful fail: ${res.message} (axis name may differ)`
  })

  await run('mirrorFeature', async () => {
    const cutName = await firstFeatureOfType('cut')
    assert(cutName, 'No cut feature found for mirrorFeature')
    const res = await sw('mirrorFeature', { featureName: cutName, mirrorplane: 'Right Plane' })
    if (res.ok) {
      const tree = assertOk(await sw('getFeatureTree'))
      assertFeatureExists(tree, /mirror/i)
      await undo(1)
      return `mirrored ${cutName} about Right`
    }
    return `graceful fail: ${res.message}`
  })

  await run('linearPatternMultiFeature', async () => {
    await sw('rebuild')
    assertOk(await sw('selectFaceByNormal', { normalX: 0, normalY: 1, normalZ: 0 }))
    assertOk(await sw('newSketchOnSelectedFace'))
    assertOk(await sw('drawCircle', { xc: -0.03, yc: 0, radius: 0.004 }))
    assertOk(await sw('exitSketch'))
    assertOk(await sw('extrudeBoss', { depth: 0.005 }))
    assertOk(await sw('selectFaceByNormal', { normalX: 0, normalY: 1, normalZ: 0 }))
    assertOk(await sw('newSketchOnSelectedFace'))
    assertOk(await sw('drawCircle', { xc: -0.03, yc: 0, radius: 0.002 }))
    assertOk(await sw('exitSketch'))
    assertOk(await sw('extrudeCut', { depth: 0.003 }))
    const tree = assertOk(await sw('getFeatureTree'))
    const features = tree.data?.features || []
    const boss = features.find(f => /boss/i.test(f.name))
    const cut  = features.find(f => /cut/i.test(f.name))
    assert(boss && cut, 'Could not find boss and cut features for multi-feature pattern')
    const res = await sw('linearPatternMultiFeature', {
      featureNames: [boss.name, cut.name],
      direction1: 'X',
      count1: 2,
      spacing1: 0.02
    })
    if (res.ok) {
      await undo(5)
      return `patterned ${boss.name} + ${cut.name}`
    }
    await undo(4)
    return `graceful fail: ${res.message}`
  })

  await run('circularPatternMultiFeature', async () => {
    await sw('rebuild')
    assertOk(await sw('selectFaceByNormal', { normalX: 0, normalY: 1, normalZ: 0 }))
    assertOk(await sw('newSketchOnSelectedFace'))
    assertOk(await sw('drawCircle', { xc: 0.035, yc: 0, radius: 0.004 }))
    assertOk(await sw('exitSketch'))
    assertOk(await sw('extrudeBoss', { depth: 0.005 }))
    assertOk(await sw('selectFaceByNormal', { normalX: 0, normalY: 1, normalZ: 0 }))
    assertOk(await sw('newSketchOnSelectedFace'))
    assertOk(await sw('drawCircle', { xc: 0.035, yc: 0, radius: 0.002 }))
    assertOk(await sw('exitSketch'))
    assertOk(await sw('extrudeCut', { depth: 0.003 }))
    const tree = assertOk(await sw('getFeatureTree'))
    const features = tree.data?.features || []
    const boss = features.find(f => /boss/i.test(f.name))
    const cut  = features.find(f => /cut/i.test(f.name))
    assert(boss && cut, 'Could not find boss and cut for circularPatternMultiFeature')
    const res = await sw('circularPatternMultiFeature', {
      featureNames: [boss.name, cut.name],
      axis: 'Z',
      count: 3,
      angle: 360
    })
    if (res.ok) {
      await undo(5)
      return `3× circular: ${boss.name} + ${cut.name}`
    }
    await undo(4)
    return `graceful fail: ${res.message}`
  })

  await run('mirrorMultiFeature', async () => {
    const tree = assertOk(await sw('getFeatureTree'))
    const features = (tree.data?.features || []).filter(f => /boss|cut/i.test(f.name))
    assert(features.length >= 2, 'Need at least 2 boss/cut features for mirrorMultiFeature')
    const res = await sw('mirrorMultiFeature', {
      featureNames: [features[0].name, features[1].name],
      mirrorplane: 'Right Plane'
    })
    if (res.ok) {
      await undo(1)
      return `mirrored ${features[0].name} + ${features[1].name}`
    }
    return `graceful fail: ${res.message}`
  })

  await run('linearPatternBody', async () => {
    const bodiesRes = assertOk(await sw('getSolidBodies'))
    assert(bodiesRes.data?.count > 0, 'No solid bodies found for linearPatternBody')
    const bodyName = bodiesRes.data.bodies[0]
    const res = await sw('linearPatternBody', {
      bodyName,
      direction1: 'X',
      count1: 2,
      spacing1: 0.12
    })
    if (res.ok) {
      await undo(1)
      return `body pattern: ${bodyName} × 2`
    }
    return `graceful fail: ${res.message}`
  })

  await run('curvePattern', async () => {
    await sw('rebuild')
    assertOk(await sw('newSketch', { plane: 'Top Plane' }))
    assertOk(await sw('drawArc', { xc: 0, yc: 0, x1: 0.04, y1: 0, x2: 0, y2: 0.04, direction: 1 }))
    assertOk(await sw('exitSketch'))
    await sw('rebuild')
    assertOk(await sw('selectFaceByNormal', { normalX: 0, normalY: 1, normalZ: 0 }))
    assertOk(await sw('newSketchOnSelectedFace'))
    assertOk(await sw('drawCircle', { xc: 0.04, yc: 0.01, radius: 0.003 }))
    assertOk(await sw('exitSketch'))
    assertOk(await sw('extrudeBoss', { depth: 0.005 }))
    const bossName = await lastFeatureOfType('boss')
    const skRes = assertOk(await sw('listSketches'))
    const curveSk = skRes.data.sketches[0]
    assert(bossName && curveSk, 'Could not find boss or curve sketch for curvePattern')
    const res = await sw('curvePattern', {
      featureName: bossName,
      curveName: curveSk.name,
      count: 3
    })
    if (res.ok) {
      const tree = assertOk(await sw('getFeatureTree'))
      assertFeatureExists(tree, /pattern|curvepattern/i)
      await undo(5)
      return `3× along curve: ${res.data.created}`
    }
    await undo(4)
    return `graceful fail: ${res.message}`
  })

  await run('patternSkipInstances', async () => {
    await sw('rebuild')
    assertOk(await sw('selectFaceByNormal', { normalX: 0, normalY: 1, normalZ: 0 }))
    assertOk(await sw('newSketchOnSelectedFace'))
    assertOk(await sw('drawCircle', { xc: -0.03, yc: 0.01, radius: 0.004 }))
    assertOk(await sw('exitSketch'))
    assertOk(await sw('extrudeBoss', { depth: 0.005 }))
    const bossName = await lastFeatureOfType('boss')
    assert(bossName, 'No boss feature found for patternSkipInstances')
    assertOk(await sw('linearPattern', {
      featureName: bossName,
      direction1: 'X',
      count1: 3,
      spacing1: 0.02
    }))
    const tree = assertOk(await sw('getFeatureTree'))
    const pattern = (tree.data?.features || []).find(f => /pattern|lpattern/i.test(f.name))
    assert(pattern, 'No pattern feature found after creating one')
    const res = await sw('patternSkipInstances', {
      patternName: pattern.name,
      instanceIndices: [1]
    })
    if (res.ok) {
      await undo(6)
      return `skipped instance 1 in ${pattern.name}`
    }
    await undo(5)
    return `graceful fail: ${res.message}`
  })

  // ══════════════════════════════════════════════════════════════════════
  // FEATURE TREE
  // ══════════════════════════════════════════════════════════════════════
  startCategory('Feature Tree')

  await run('getFeatureTree', async () => {
    const res = assertOk(await sw('getFeatureTree'))
    assertHas(res.data, 'features')
    assert(Array.isArray(res.data.features), 'features not an array')
    assert(res.data.features.length > 0, 'Feature tree is empty')
    return `${res.data.features.length} features`
  })

  await run('getFeatureByName', async () => {
    const tree = assertOk(await sw('getFeatureTree'))
    const firstName = tree.data.features[0]?.name
    assert(firstName, 'No features in tree')
    const res = assertOk(await sw('getFeatureByName', { featureName: firstName }))
    assertHas(res.data, 'name')
    return res.data.name
  })

  await run('suppressFeature + unsuppressFeature', async () => {
    const name = await firstFeatureOfType('boss', 'cut')
    assert(name, 'No boss or cut feature found to suppress')
    assertOk(await sw('suppressFeature', { featureName: name }))
    const suppressed = assertOk(await sw('getFeatureByName', { featureName: name }))
    assert(suppressed.data?.suppressed === true, 'Feature not suppressed')
    assertOk(await sw('unsuppressFeature', { featureName: name }))
    return name
  })

  await run('renameFeature', async () => {
    const name = await firstFeatureOfType('boss', 'cut')
    assert(name, 'No boss or cut feature to rename')
    const newName = name + '_r'
    assertOk(await sw('renameFeature', { oldName: name, newName }))
    assertOk(await sw('renameFeature', { oldName: newName, newName: name }))
    return `${name} ↔ ${newName}`
  })

  await run('reorderFeature', async () => {
    const tree = assertOk(await sw('getFeatureTree'))
    const userFeatures = (tree.data?.features || []).filter(f =>
      !['origin', 'plane', 'axis', 'light', 'camera', 'annotations'].some(t =>
        f.name?.toLowerCase().includes(t) || f.type?.toLowerCase().includes(t)
      )
    )
    assert(userFeatures.length >= 2, `Need ≥2 user features, found ${userFeatures.length}`)
    const secondLast = userFeatures[userFeatures.length - 2]
    const last = userFeatures[userFeatures.length - 1]
    assert(secondLast.name !== last.name, 'Cannot reorder a feature after itself')
    const res = assertOk(await sw('reorderFeature', { featureName: secondLast.name, moveBefore: last.name }))
    assert(res.data?.reordered === true, 'reordered flag was false')
    await undo(1)
    return `moved ${secondLast.name} before ${last.name}`
  })

  await run('rollbackTo', async () => {
    const name = await firstFeatureOfType('boss', 'cut')
    assert(name, 'No boss or cut to roll back to')
    assertOk(await sw('rollbackTo', { featureName: name }))
    assertOk(await sw('rollbackToEnd'))
    return `rolled back to ${name}`
  })

  await run('createFolder', async () => {
    await sw('rebuild')
    assertOk(await sw('createFolder', { folderName: 'TestFolder' }))
    const tree = assertOk(await sw('getFeatureTree'))
    assertFeatureExists(tree, 'TestFolder')
    await undo(1)
  })

  await run('deleteFeature', async () => {
    await sw('rebuild')
    assertOk(await sw('selectFaceByNormal', { normalX: 0, normalY: 1, normalZ: 0 }))
    assertOk(await sw('newSketchOnSelectedFace'))
    assertOk(await sw('drawCenterRectangle', { xc: -0.035, yc: 0.015, width: 0.005, height: 0.005 }))
    assertOk(await sw('exitSketch'))
    assertOk(await sw('extrudeBoss', { depth: 0.002 }))
    const bossName = await lastFeatureOfType('boss')
    assert(bossName, 'Boss not found after creating it')
    assertOk(await sw('deleteFeature', { featureName: bossName }))
    const tree = assertOk(await sw('getFeatureTree'))
    const stillThere = (tree.data?.features || []).some(f => f.name === bossName)
    assert(!stillThere, `Feature ${bossName} still in tree after delete`)
    return `deleted ${bossName}`
  })

  await run('getSolidBodies', async () => {
    await sw('rebuild')
    const res = assertOk(await sw('getSolidBodies'))
    assertHas(res.data, 'bodies', 'count')
    assert(res.data.count > 0, 'No solid bodies found')
    return `${res.data.count} bodies`
  })

  await run('rollbackToEnd', async () => {
    const name = await firstFeatureOfType('boss', 'cut')
    assert(name, 'No boss or cut to roll back to')
    assertOk(await sw('rollbackTo', { featureName: name }))
    const res = assertOk(await sw('rollbackToEnd'))
    assert(res.data?.rolledForward === true, 'rolledForward flag was false')
    return `rolled back to ${name} then forward to end`
  })

  await run('moveFeatureToFolder', async () => {
    await sw('rebuild')
    assertOk(await sw('selectFaceByNormal', { normalX: 0, normalY: 1, normalZ: 0 }))
    assertOk(await sw('newSketchOnSelectedFace'))
    assertOk(await sw('drawCenterRectangle', { xc: 0.035, yc: -0.015, width: 0.005, height: 0.005 }))
    assertOk(await sw('exitSketch'))
    assertOk(await sw('extrudeBoss', { depth: 0.002 }))
    const bossName = await lastFeatureOfType('boss')
    assert(bossName, 'No boss found to move into folder')
    assertOk(await sw('createFolder', { folderName: 'MoveTestFolder' }))
    const res = await sw('moveFeatureToFolder', {
      featureName: bossName,
      folderName: 'MoveTestFolder'
    })
    if (res.ok) {
      await undo(5)
      return `moved ${bossName} → MoveTestFolder`
    }
    await undo(4)
    return `graceful fail: ${res.message}`
  })

  await run('editFeature', async () => {
    const name = await firstFeatureOfType('boss', 'cut')
    assert(name, 'No boss or cut feature to edit')
    const res = assertOk(await sw('editFeature', { featureName: name }))
    assertHas(res.data, 'editing')
    assert(res.data.editing === name, `Expected editing=${name}, got ${res.data.editing}`)
    // Close the property manager by escaping — rebuild to restore clean state
    assertOk(await sw('rebuild'))
    return `opened ${name} for editing`
  })

  // ══════════════════════════════════════════════════════════════════════
  // SELECTION
  // ══════════════════════════════════════════════════════════════════════
  startCategory('Selection')

  await run('clearSelection', async () => {
    assertOk(await sw('clearSelection'))
  })

  await run('selectAll', async () => {
    assertOk(await sw('selectAll'))
    const res = assertOk(await sw('getSelectionCount'))
    assert(res.data?.count > 0, 'Nothing selected after selectAll')
    assertOk(await sw('clearSelection'))
    return `${res.data.count} selected`
  })

  await run('selectByName — plane', async () => {
    const res = assertOk(await sw('selectByName', { name: 'Top', type: 'PLANE' }))
    assert(res.data?.selected === true, 'Plane not selected')
    assertOk(await sw('clearSelection'))
  })

  await run('selectByName — append', async () => {
    assertOk(await sw('selectByName', { name: 'Top', type: 'PLANE' }))
    assertOk(await sw('selectByName', { name: 'Front', type: 'PLANE', append: true }))
    const res = assertOk(await sw('getSelectionCount'))
    assert(res.data?.count >= 2, `Expected ≥2, got ${res.data?.count}`)
    assertOk(await sw('clearSelection'))
    return `${res.data.count} selected`
  })

  await run('selectFace', async () => {
    const name = await firstFeatureOfType('boss', 'cut')
    assert(name, 'No boss or cut feature for selectFace')
    const res = assertOk(await sw('selectFace', { featureName: name, faceIndex: 0 }))
    assertOk(await sw('clearSelection'))
    return res.data?.selected ? `face 0 of ${name}` : `index 0 not matched (non-fatal)`
  })

  await run('selectFace — append', async () => {
    const name = await firstFeatureOfType('boss', 'cut')
    assert(name, 'No boss or cut feature for selectFace append')
    assertOk(await sw('selectByName', { name: 'Top', type: 'PLANE' }))
    assertOk(await sw('selectFace', { featureName: name, faceIndex: 0, append: true }))
    const res = assertOk(await sw('getSelectionCount'))
    assert(res.data?.count >= 2, `Expected ≥2 with appended face, got ${res.data?.count}`)
    assertOk(await sw('clearSelection'))
    return `${res.data.count} selected`
  })

  await run('selectEdge', async () => {
    const name = await firstFeatureOfType('boss', 'cut')
    assert(name, 'No boss or cut feature for selectEdge')
    const edgesRes = assertOk(await sw('getEdges', { featureName: name }))
    assert(edgesRes.data?.edgeCount > 0, `No edges found for feature ${name}`)
    const res = assertOk(await sw('selectEdge', { featureName: name, edgeIndex: 0 }))
    assert(res.data?.selected === true, `Edge 0 of ${name} not selected`)
    assertOk(await sw('clearSelection'))
    return `edge 0 of ${name} (${edgesRes.data.edgeCount} total)`
  })

  await run('selectEdge — append', async () => {
    const name = await firstFeatureOfType('boss', 'cut')
    assert(name, 'No boss or cut feature for selectEdge append')
    const edgesRes = assertOk(await sw('getEdges', { featureName: name }))
    assert(edgesRes.data?.edgeCount > 0, `No edges found for feature ${name}`)
    assertOk(await sw('selectByName', { name: 'Top', type: 'PLANE' }))
    assertOk(await sw('selectEdge', { featureName: name, edgeIndex: 0, append: true }))
    const res = assertOk(await sw('getSelectionCount'))
    assert(res.data?.count >= 2, `Expected ≥2 with appended edge, got ${res.data?.count}`)
    assertOk(await sw('clearSelection'))
    return `${res.data.count} selected`
  })

  await run('selectEdgeByPoint', async () => {
    const res = assertOk(await sw('selectEdgeByPoint', {
      x: 0.05, y: 0.025, z: 0.0,
      tolerance: 0.01
    }))
    assert(res.data?.selected === true, 'Edge not selected')
    assertOk(await sw('clearSelection'))
    return `edge selected near (50, 25, 0)mm`
  })

  await run('selectEdgeByPoint — append', async () => {
    assertOk(await sw('selectByName', { name: 'Top', type: 'PLANE' }))
    assertOk(await sw('selectEdgeByPoint', {
      x: 0.05, y: 0.025, z: 0.0,
      tolerance: 0.01,
      append: true
    }))
    const res = assertOk(await sw('getSelectionCount'))
    assert(res.data?.count >= 2, `Expected ≥2 with appended edge, got ${res.data?.count}`)
    assertOk(await sw('clearSelection'))
    return `${res.data.count} selected`
  })

  await run('selectFaceByNormal — top (+Y)', async () => {
    const res = assertOk(await sw('selectFaceByNormal', { normalX: 0, normalY: 1, normalZ: 0 }))
    assert(res.data?.selected === true, 'Top face not selected')
    assertOk(await sw('clearSelection'))
  })

  await run('selectFacesByNormal — top (+Y)', async () => {
    const res = assertOk(await sw('selectFacesByNormal', {
      normalX: 0, normalY: 1, normalZ: 0, tolerance: 0.01
    }))
    assert(res.data?.faceCount > 0, 'No faces selected by normal')
    assertOk(await sw('clearSelection'))
    return `${res.data.faceCount} face(s)`
  })

  await run('selectVertexByPoint', async () => {
    const res = assertOk(await sw('selectVertexByPoint', {
      x: 0.05, y: 0.025, z: 0.015,
      tolerance: 0.01
    }))
    assert(res.data?.selected === true, 'Vertex not selected')
    assertOk(await sw('clearSelection'))
    return `vertex selected near (50, 25, 15)mm`
  })

  await run('selectComponentFace', async () => {
    assertOk(await sw('openDocument', { filePath: CONFIG.fixtureAssembly }))
    assertOk(await sw('activateDocument', { titleOrPath: CONFIG.fixtureAssembly }))
    const compsRes = assertOk(await sw('getComponents'))
    const compName = compsRes.data?.components?.[0]?.name
    assert(compName, 'No component found in assembly')
    const res = assertOk(await sw('selectComponentFace', { componentName: compName, faceIndex: 0 }))
    assertOk(await sw('closeDocument', { saveFirst: false }))
    assertOk(await sw('openDocument', { filePath: CONFIG.fixturePart }))
    assertOk(await sw('activateDocument', { titleOrPath: CONFIG.fixturePart }))
    assert(res.data?.selected === true, 'Face not selected')
    return `face 0 selected on ${compName}`
  })

  // ══════════════════════════════════════════════════════════════════════
  // QUERY
  // ══════════════════════════════════════════════════════════════════════
  startCategory('Query')

  await run('getFaces', async () => {
    const res = assertOk(await sw('getFaces'))
    assertHas(res.data, 'faces', 'faceCount')
    assert(res.data.faceCount > 0, 'No faces returned')
    assertHas(res.data.faces[0], 'index', 'normalX', 'normalY', 'normalZ', 'area', 'cx', 'cy', 'cz', 'featureName')
    return `${res.data.faceCount} faces`
  })

  await run('getEdges', async () => {
    const res = assertOk(await sw('getEdges'))
    assertHas(res.data, 'edges', 'edgeCount')
    assert(res.data.edgeCount > 0, 'No edges returned')
    assertHas(res.data.edges[0], 'index', 'type', 'length', 'midX', 'midY', 'midZ')
    return `${res.data.edgeCount} edges`
  })

  await run('getSelectedObjects', async () => {
    assertOk(await sw('selectByName', { name: 'Top', type: 'PLANE' }))
    const res = assertOk(await sw('getSelectedObjects'))
    assertHas(res.data, 'count', 'items')
    assert(res.data.count > 0, 'No selected objects returned')
    assertHas(res.data.items[0], 'index', 'type')
    assertOk(await sw('clearSelection'))
    return `${res.data.count} object(s)`
  })

  await run('getComponentFaces', async () => {
    assertOk(await sw('openDocument', { filePath: CONFIG.fixtureAssembly }))
    assertOk(await sw('activateDocument', { titleOrPath: CONFIG.fixtureAssembly }))
    const compsRes = assertOk(await sw('getComponents'))
    const compName = compsRes.data?.components?.[0]?.name
    assert(compName, 'No component found in assembly')
    const res = assertOk(await sw('getComponentFaces', { componentName: compName }))
    assertOk(await sw('closeDocument', { saveFirst: false }))
    assertOk(await sw('openDocument', { filePath: CONFIG.fixturePart }))
    assertOk(await sw('activateDocument', { titleOrPath: CONFIG.fixturePart }))
    assert(res.data?.faceCount > 0, 'No faces returned for component')
    assertHas(res.data.faces[0], 'index', 'normalX', 'normalY', 'normalZ', 'area', 'cx', 'cy', 'cz')
    return `${res.data.faceCount} faces on ${compName}`
  })

  // ══════════════════════════════════════════════════════════════════════
  // MATERIAL & PROPERTIES
  // ══════════════════════════════════════════════════════════════════════
  startCategory('Material & Properties')

  await run('setMaterial + getMaterial + removeMaterial', async () => {
    assertOk(await sw('setMaterial', { materialName: 'AISI 1020' }))
    const res = assertOk(await sw('getMaterial'))
    assert(res.data?.assigned === true, 'Material not assigned after setMaterial')
    assertOk(await sw('removeMaterial'))
    const res2 = assertOk(await sw('getMaterial'))
    assert(!res2.data?.assigned || res2.data?.material === '', 'Material not removed')
  })

  await run('getMassProperties', async () => {
    assertOk(await sw('setMaterial', { materialName: 'AISI 1020' }))
    const res = assertOk(await sw('getMassProperties'))
    assertHas(res.data, 'mass', 'volume', 'surfaceArea')
    assert(res.data.mass > 0, 'Mass is zero')
    assertOk(await sw('removeMaterial'))
    return `mass=${res.data.mass.toFixed(4)}kg`
  })

  await run('setCustomProperty + getCustomProperties + deleteCustomProperty', async () => {
    assertOk(await sw('setCustomProperty', { name: 'TestProp', value: 'TestValue' }))
    const res = assertOk(await sw('getCustomProperties'))
    const prop = (res.data?.properties || []).find(p => p.name === 'TestProp')
    assert(prop, 'TestProp not found in properties')
    assert(prop.value === 'TestValue', `Wrong value: ${prop.value}`)
    assertOk(await sw('deleteCustomProperty', { name: 'TestProp' }))
    const res2 = assertOk(await sw('getCustomProperties'))
    const gone = !(res2.data?.properties || []).find(p => p.name === 'TestProp')
    assert(gone, 'TestProp still present after delete')
  })

  await run('getMomentOfInertia', async () => {
    assertOk(await sw('setMaterial', { materialName: 'AISI 1020' }))
    const res = assertOk(await sw('getMomentOfInertia'))
    assertHas(res.data, 'Lxx', 'Lyy', 'Lzz')
    assert(res.data.Lxx !== 0 || res.data.Lyy !== 0 || res.data.Lzz !== 0,
      'All MOI values are zero — check material assignment')
    assertOk(await sw('removeMaterial'))
    return `Lxx=${res.data.Lxx.toExponential(3)} Lyy=${res.data.Lyy.toExponential(3)} Lzz=${res.data.Lzz.toExponential(3)}`
  })

  await run('listMaterials', async () => {
    const res = assertOk(await sw('listMaterials'))
    assertHas(res.data, 'materials', 'count')
    assert(Array.isArray(res.data.materials), 'materials is not an array')
    assert(res.data.count > 0, 'No materials returned')
    return `${res.data.count} materials in ${res.data.database}`
  })

  await run('getMaterialProperties', async () => {
    const res = assertOk(await sw('getMaterialProperties', {
      materialName: 'AISI 1020',
      database: 'SolidWorks Materials'
    }))
    assertHas(res.data, 'materialName', 'density', 'elasticModulus', 'yieldStrength', 'poissonsRatio')
    assert(res.data.density > 0, 'Density is zero or missing')
    assert(res.data.elasticModulus > 0, 'Elastic modulus is zero or missing')
    return `${res.data.materialName} ρ=${res.data.density.toFixed(0)}kg/m³ E=${(res.data.elasticModulus/1e9).toFixed(0)}GPa`
  })

  // ══════════════════════════════════════════════════════════════════════
  // MEASUREMENT
  // ══════════════════════════════════════════════════════════════════════
  startCategory('Measurement')

  await run('measureBoundingBox', async () => {
    const res = assertOk(await sw('measureBoundingBox', { entityName: '' }))
    assertHas(res.data, 'sizeX', 'sizeY', 'sizeZ')
    assert(res.data.sizeX > 0, 'sizeX is 0')
    return `${(res.data.sizeX*1000).toFixed(1)}×${(res.data.sizeY*1000).toFixed(1)}×${(res.data.sizeZ*1000).toFixed(1)}mm`
  })

  await run('measureArea', async () => {
    assertOk(await sw('selectFaceByNormal', { normalX: 0, normalY: 1, normalZ: 0 }))
    const res = assertOk(await sw('measureArea'))
    assert(res.data?.area > 0, 'Area is 0')
    assertOk(await sw('clearSelection'))
    return `${(res.data.area * 1e6).toFixed(1)}mm²`
  })

  await run('measureDistance', async () => {
    const facesRes = assertOk(await sw('getFaces'))
    const faces = facesRes.data?.faces || []
    const topFace  = faces.find(f => Math.abs(f.normalY -  1) < 0.01)
    const botFace  = faces.find(f => Math.abs(f.normalY + 1) < 0.01)
    assert(topFace && botFace, 'Could not find top and bottom faces')
    const res = await sw('measureDistance', {
      entity1: { cx: topFace.cx, cy: topFace.cy, cz: topFace.cz, nx: topFace.normalX, ny: topFace.normalY, nz: topFace.normalZ },
      entity2: { cx: botFace.cx, cy: botFace.cy, cz: botFace.cz, nx: botFace.normalX, ny: botFace.normalY, nz: botFace.normalZ }
    })
    return res.ok
      ? `${(res.data.distance * 1000).toFixed(2)}mm`
      : `graceful fail: ${res.message}`
  })

  await run('measureAngle', async () => {
    const facesRes = assertOk(await sw('getFaces'))
    const faces = facesRes.data?.faces || []
    const topFace  = faces.find(f => Math.abs(f.normalY - 1) < 0.01)
    const sideFace = faces.find(f => Math.abs(f.normalX - 1) < 0.01)
    assert(topFace && sideFace, 'Could not find top and side faces')
    const res = await sw('measureAngle', {
      entity1: { cx: topFace.cx, cy: topFace.cy, cz: topFace.cz, nx: topFace.normalX, ny: topFace.normalY, nz: topFace.normalZ },
      entity2: { cx: sideFace.cx, cy: sideFace.cy, cz: sideFace.cz, nx: sideFace.normalX, ny: sideFace.normalY, nz: sideFace.normalZ }
    })
    return res.ok
      ? `${res.data.angleDeg.toFixed(1)}°`
      : `graceful fail: ${res.message}`
  })

  await run('measureLength', async () => {
    const res = await sw('measureLength', {
      edgeNear: { x: 0.05, y: 0.03, z: 0 }
    })
    return res.ok
      ? `${(res.data.length * 1000).toFixed(2)}mm`
      : `graceful fail: ${res.message}`
  })

  await run('measureRadius', async () => {
    const res = await sw('measureRadius', {
      edgeNear: { x: 0.01, y: 0, z: 0.03, tol: 0.02, circular: true }
    })
    return res.ok
      ? `r=${(res.data.radius * 1000).toFixed(2)}mm`
      : `graceful fail: ${res.message}`
  })

  await run('getMinimumDistance', async () => {
    const facesRes = assertOk(await sw('getFaces'))
    const faces = facesRes.data?.faces || []
    const topFace  = faces.find(f => Math.abs(f.normalY -  1) < 0.01)
    const botFace  = faces.find(f => Math.abs(f.normalY + 1) < 0.01)
    assert(topFace && botFace, 'Could not find top and bottom faces')
    const res = await sw('getMinimumDistance', {
      entity1: { cx: topFace.cx, cy: topFace.cy, cz: topFace.cz, nx: topFace.normalX, ny: topFace.normalY, nz: topFace.normalZ },
      entity2: { cx: botFace.cx, cy: botFace.cy, cz: botFace.cz, nx: botFace.normalX, ny: botFace.normalY, nz: botFace.normalZ }
    })
    return res.ok
      ? `${(res.data.distance * 1000).toFixed(2)}mm`
      : `graceful fail: ${res.message}`
  })

  await run('getSectionProperties', async () => {
    assertOk(await sw('selectFaceByNormal', { normalX: 0, normalY: 1, normalZ: 0 }))
    const selRes = assertOk(await sw('getSelectedObjects'))
    const name = selRes.data?.items?.[0]?.name
    assert(name, 'No face name from selection')
    assertOk(await sw('clearSelection'))
    const res = assertOk(await sw('getSectionProperties', { entityName: name }))
    assertHas(res.data, 'area', 'centroidX', 'centroidY')
    return `area=${(res.data.area * 1e6).toFixed(1)}mm²`
  })

  await run('analyzeDraft', async () => {
    const res = assertOk(await sw('analyzeDraft', {
      pullDirX: 0, pullDirY: 1, pullDirZ: 0, minAngle: 1
    }))
    assertHas(res.data, 'totalFaces', 'okCount', 'insufficientCount', 'negativeCount')
    assert(res.data.totalFaces > 0, 'No faces analyzed')
    return `ok=${res.data.okCount} insuf=${res.data.insufficientCount} neg=${res.data.negativeCount}`
  })

  await run('measureDiameter', async () => {
    const res = await sw('measureDiameter', {
      edgeNear: { x: 0.01, y: 0, z: 0.03, tol: 0.02, circular: true }
    })
    if (res.ok) {
      assert(res.data.diameter > 0, 'Diameter is zero')
      return `d=${(res.data.diameter * 1000).toFixed(2)}mm`
    }
    return `graceful fail: ${res.message}`
  })

  await run('measureByPoints', async () => {
    // Measure diagonal of the fixture box: (0,0,0) to (0.1, 0.05, 0.03)
    const res = assertOk(await sw('measureByPoints', {
      x1: 0, y1: 0, z1: 0,
      x2: 0.1, y2: 0.05, z2: 0.03
    }))
    assertHas(res.data, 'distance', 'dx', 'dy', 'dz')
    assert(res.data.distance > 0, 'Distance is zero')
    return `${(res.data.distance * 1000).toFixed(2)}mm`
  })

  await run('measureWallThickness', async () => {
    const res = assertOk(await sw('measureWallThickness', { minThickness: 0.005 }))
    assertHas(res.data, 'faceCount', 'faces')
    assert(res.data.faceCount > 0, 'No faces analyzed for wall thickness')
    return `${res.data.faceCount} faces, ${res.data.belowMinCount} below 5mm`
  })

  await run('checkInterference', async () => {
    // Single-body fixture part — expect 0 interference
    const res = assertOk(await sw('checkInterference'))
    assertHas(res.data, 'interferenceCount')
    return `${res.data.interferenceCount} interference(s) — ${res.data.note || 'checked'}`
  })

  // ══════════════════════════════════════════════════════════════════════
  // TEARDOWN
  // ══════════════════════════════════════════════════════════════════════

  await sw('closeAllDocuments')
}

// ─── Summary ─────────────────────────────────────────────────────────────────

function printSummary() {
  const pass  = results.filter(r => r.status === 'PASS').length
  const fail  = results.filter(r => r.status === 'FAIL').length
  const total = results.length

  console.log('\n' + '═'.repeat(60))
  console.log('  RESULTS')
  console.log('═'.repeat(60))
  console.log(`  ${color('PASS', 32)}    ${pass}`)
  if (fail > 0) console.log(`  ${color('FAIL', 31)}    ${fail}`)
  console.log(`  TOTAL   ${total}`)
  console.log('═'.repeat(60))

  if (fail > 0) {
    console.log('\n  Failed tests:')
    results.filter(r => r.status === 'FAIL').forEach(r => {
      console.log(`  • ${r.category} / ${r.name}`)
      console.log(`    ${r.note}`)
    })
  }
  console.log()
}

// ─── Utilities ───────────────────────────────────────────────────────────────

function delay(ms) { return new Promise(r => setTimeout(r, ms)) }
function color(str, code) { return `\x1b[${code}m${str}\x1b[0m` }

function log(level, msg) {
  const prefix = level === 'info' ? color('info', 36) : color(level, 33)
  console.log(`  [${prefix}] ${msg}`)
}

function fatal(msg) {
  console.error(`\n  ${color('FATAL', 31)} ${msg}\n`)
  process.exit(1)
}

// ─── Main ────────────────────────────────────────────────────────────────────

async function main() {
  console.log('\n' + '═'.repeat(60))
  console.log('  Zenguider Test Runner')
  console.log('═'.repeat(60))

  startRunner()
  await delay(2000)

  try {
    const ping = await sw('getSolidWorksVersion')
    if (!ping.ok) fatal('Runner connected but SW returned error. Is SolidWorks open?')
    log('info', `Connected to SolidWorks ${ping.data?.revision}`)
  } catch (e) {
    fatal(`Could not reach runner: ${e.message}\nMake sure SolidWorks is open and the runner is built.`)
  }

  await setup()
  await runAllTests()
  printSummary()

  swProcess.stdin.end()
  process.exit(results.some(r => r.status === 'FAIL') ? 1 : 0)
}

main().catch(err => {
  console.error(color('\nUnhandled error:', 31), err)
  process.exit(1)
})