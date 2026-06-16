import { systemPrompt } from '$src/prompts/system'
import { buildSolidworksTools } from '$src/commands/build'
import { solidworksCommands, buildAllToolCommands } from '$src/commands/commands'

const captureTool = {
  name: 'captureScreenshot',
  description: 'Captures a screenshot of the open SolidWorks window so you can see what is currently on screen',
  input_schema: {
    type: 'object',
    properties: {}
  }
}

const solidworksCommandNames = new Set(solidworksCommands.map((c) => c.name))

const allTools = [captureTool, ...buildSolidworksTools(buildAllToolCommands())]

const mergeAbortSignals = (a, b) => {
  const merged = new AbortController()
  if (a.aborted || b.aborted) {
    merged.abort()
    return merged.signal
  }
  const onAbort = () => {
    merged.abort()
  }
  a.addEventListener('abort', onAbort, { once: true })
  b.addEventListener('abort', onAbort, { once: true })
  return merged.signal
}

const emitStreamIssueToMain = (summary) => {
  if (!window.electronAPI || !window.electronAPI.logAgentActivity) {
    return
  }
  if (summary.aborted) {
    return
  }
  const stopReason = summary.stopReason
  const textDeltaChars = summary.textDeltaChars
  const thinkingDeltaChars = summary.thinkingDeltaChars ?? 0
  const parseErrorCount = summary.parseErrorCount
  let issue = null
  if (parseErrorCount > 0) {
    issue = 'parse_errors'
  }
  else if (stopReason === 'max_tokens') {
    issue = 'max_tokens'
  }
  else if (thinkingDeltaChars > 0 && textDeltaChars === 0 && stopReason === 'end_turn') {
    issue = 'thinking_only_no_visible_text'
  }
  else if (stopReason === 'end_turn' && textDeltaChars === 0) {
    issue = 'empty_visible_reply'
  }
  else if (stopReason == null && textDeltaChars === 0) {
    issue = 'missing_stop_reason'
  }
  if (issue == null) {
    return
  }
  window.electronAPI.logAgentActivity({
    type: 'stream_issue',
    issue,
    stopReason,
    textDeltaChars,
    thinkingDeltaChars,
    parseErrorCount,
    hadToolUseStart: summary.hadToolUseStart,
    sawMessageStop: summary.sawMessageStop
  })
}

const emitApiErrorToMain = (status, detail) => {
  if (!window.electronAPI || !window.electronAPI.logAgentActivity) {
    return
  }
  window.electronAPI.logAgentActivity({
    type: 'api_error',
    status: status == null ? null : status,
    message: String(detail || '').slice(0, 800)
  })
}

const MAX_API_FETCH_ATTEMPTS = 6

const sleepAbortable = (ms, signal) => {
  if (ms <= 0) {
    return Promise.resolve()
  }
  return new Promise((resolve, reject) => {
    if (signal.aborted) {
      const err = new Error('Aborted')
      err.name = 'AbortError'
      reject(err)
      return
    }
    const t = setTimeout(() => {
      signal.removeEventListener('abort', onAbort)
      resolve()
    }, ms)
    const onAbort = () => {
      clearTimeout(t)
      signal.removeEventListener('abort', onAbort)
      const err = new Error('Aborted')
      err.name = 'AbortError'
      reject(err)
    }
    signal.addEventListener('abort', onAbort, { once: true })
  })
}

const parseRetryAfterMs = (response) => {
  const raw = response.headers && response.headers.get
    ? response.headers.get('retry-after')
    : null
  if (raw == null || raw === '') {
    return null
  }
  const sec = parseInt(raw, 10)
  if (!Number.isFinite(sec) || sec < 0) {
    return null
  }
  return Math.min(120000, sec * 1000)
}

const friendlyMessageForHttpStatus = (status) => {
  if (status === 429) {
    return 'The AI is getting a lot of requests right now. We waited and tried again, but it is still busy. Please wait a minute and try your message again.'
  }
  if (status === 503) {
    return 'The AI service is temporarily unavailable. Please try again in a little while.'
  }
  if (status === 401 || status === 403) {
    return 'There is a problem with the AI account setup (API key). Please check your configuration.'
  }
  if (status === 400) {
    return 'The AI could not accept that request. Try a shorter message, or start a new chat if the conversation is very long.'
  }
  return 'We could not reach the AI. Please try again in a moment.'
}

const throwHttpApiError = (status, detail) => {
  const err = new Error(`Anthropic API ${status}: ${detail.slice(0, 500)}`)
  err.friendlyUserMessage = friendlyMessageForHttpStatus(status)
  throw err
}

const sseDataPayload = (rawLine) => {
  const line = rawLine.replace(/^\ufeff/, '').replace(/\r$/, '')
  if (!line.startsWith('data')) {
    return null
  }
  if (!line.startsWith('data:')) {
    return null
  }
  const rest = line.slice(5).replace(/^\s*/, '')
  return rest
}

const buildAssistantContentFromBlocks = (blocksByIndex, toolPartialByIndex) => {
  const keys = [...blocksByIndex.keys()].sort((a, b) => a - b)
  const out = []
  for (let i = 0; i < keys.length; i++) {
    const idx = keys[i]
    const b = blocksByIndex.get(idx)
    if (!b || !b.type) {
      continue
    }
    if (b.type === 'tool_use') {
      const raw = toolPartialByIndex.get(idx) || ''
      let input = {}
      try {
        input = raw ? JSON.parse(raw) : {}
      }
      catch {
        input = {}
      }
      out.push({ type: 'tool_use', id: b.id, name: b.name, input })
    }
    else if (b.type === 'thinking') {
      out.push({
        type: 'thinking',
        thinking: b.thinking || '',
        signature: b.signature || ''
      })
    }
    else if (b.type === 'text' && b.text) {
      out.push({ type: 'text', text: b.text })
    }
  }
  return out
}

const addCacheBreakpointToMessages = (messages) => {
  if (messages.length < 2) {
    return messages
  }
  const result = messages.map((msg, i) => ({ ...msg }))
  const lastHistoryIndex = messages.length - 2
  const msg = result[lastHistoryIndex]
  if (typeof msg.content === 'string') {
    result[lastHistoryIndex] = {
      ...msg,
      content: [
        {
          type: 'text',
          text: msg.content,
          cache_control: { type: 'ephemeral' }
        }
      ]
    }
  }
  else if (Array.isArray(msg.content) && msg.content.length > 0) {
    const blocks = msg.content.map((block, j) => ({ ...block }))
    blocks[blocks.length - 1] = { ...blocks[blocks.length - 1], cache_control: { type: 'ephemeral' } }
    result[lastHistoryIndex] = { ...msg, content: blocks }
  }
  return result
}

const streamResponse = async (messages, tools, signal, onChunk) => {
  const apiKey = import.meta.env.VITE_ANTHROPIC_API_KEY
  const streamTimeoutMs = 240000
  const timeoutCtl = new AbortController()
  let timedOut = false
  const timeoutId = setTimeout(() => {
    timedOut = true
    timeoutCtl.abort()
  }, streamTimeoutMs)
  const netSignal = mergeAbortSignals(signal, timeoutCtl.signal)
  try {
    let userWasToldAboutRetry = false
    let response = null
    for (let fetchAttempt = 1; fetchAttempt <= MAX_API_FETCH_ATTEMPTS; fetchAttempt++) {
      response = await fetch('https://api.anthropic.com/v1/messages', {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          'x-api-key': apiKey,
          'anthropic-version': '2023-06-01',
          'anthropic-dangerous-direct-browser-access': 'true',
          'anthropic-beta': 'prompt-caching-2024-07-31'
        },
        body: JSON.stringify({
          // model: 'claude-sonnet-4-6',
          model: 'claude-haiku-4-5',
          max_tokens: 8192,
          stream: true,
          system: [
            {
              type: 'text',
              text: systemPrompt,
              cache_control: { type: 'ephemeral' }
            }
          ],
          tools: tools.map((tool, i) =>
            i === tools.length - 1
              ? { ...tool, cache_control: { type: 'ephemeral' } }
              : tool
          ),
          messages: addCacheBreakpointToMessages(messages)
        }),
        signal: netSignal
      })
      if (!response.ok) {
        let detail = ''
        try {
          detail = await response.text()
        }
        catch {
        }
        const willRetry = (response.status === 429 || response.status === 503) && fetchAttempt < MAX_API_FETCH_ATTEMPTS
        if (willRetry) {
          if (!userWasToldAboutRetry) {
            userWasToldAboutRetry = true
            onChunk(`\n\nI've hit a rate limit. I'll try again. This may take longer than usual. \n\n`)
          }
          let waitMs = parseRetryAfterMs(response)
          if (waitMs == null || waitMs < 1500) {
            waitMs = Math.min(45000, 2000 * Math.pow(2, fetchAttempt - 1) + Math.floor(Math.random() * 900))
          }
          await sleepAbortable(waitMs, netSignal)
          continue
        }
        emitApiErrorToMain(response.status, detail)
        throwHttpApiError(response.status, detail)
      }
      break
    }
    const reader = response.body.getReader()
    const decoder = new TextDecoder()
    let stopReason = null
    let toolUseBlock = null
    let accumulatedInput = ''
    let lastToolUseIndex = null
    const blocksByIndex = new Map()
    const toolPartialByIndex = new Map()
    let lineBuffer = ''
    let streamDone = false
    let textDeltaChars = 0
    let thinkingDeltaChars = 0
    let parseErrorCount = 0
    let sawMessageStop = false
    const handleSseLine = (rawLine) => {
      const data = sseDataPayload(rawLine)
      if (data == null) {
        return
      }
      if (data === '[DONE]') {
        streamDone = true
        return
      }
      try {
        const parsed = JSON.parse(data)
        if (parsed.type === 'content_block_start') {
          const idx = parsed.index
          const cb = parsed.content_block
          if (cb.type === 'tool_use') {
            toolUseBlock = cb
            lastToolUseIndex = idx
            toolPartialByIndex.set(idx, '')
            blocksByIndex.set(idx, { type: 'tool_use', id: cb.id, name: cb.name })
          }
          else if (cb.type === 'text') {
            blocksByIndex.set(idx, { type: 'text', text: cb.text || '' })
          }
          else if (cb.type === 'thinking') {
            blocksByIndex.set(idx, {
              type: 'thinking',
              thinking: cb.thinking || '',
              signature: cb.signature || ''
            })
          }
        }
        if (parsed.type === 'content_block_delta') {
          const idx = parsed.index
          const d = parsed.delta
          if (d.type === 'text_delta' && typeof d.text === 'string') {
            textDeltaChars += d.text.length
            onChunk(d.text)
            const b = blocksByIndex.get(idx) || { type: 'text', text: '' }
            b.type = 'text'
            b.text = (b.text || '') + d.text
            blocksByIndex.set(idx, b)
          }
          if (d.type === 'thinking_delta' && typeof d.thinking === 'string') {
            thinkingDeltaChars += d.thinking.length
            const b = blocksByIndex.get(idx) || { type: 'thinking', thinking: '', signature: '' }
            b.type = 'thinking'
            b.thinking = (b.thinking || '') + d.thinking
            blocksByIndex.set(idx, b)
          }
          if (d.type === 'signature_delta' && typeof d.signature === 'string') {
            const b = blocksByIndex.get(idx) || { type: 'thinking', thinking: '', signature: '' }
            b.type = 'thinking'
            b.signature = d.signature
            blocksByIndex.set(idx, b)
          }
          if (d.type === 'input_json_delta' && typeof d.partial_json === 'string') {
            const prev = toolPartialByIndex.get(idx) || ''
            const next = prev + d.partial_json
            toolPartialByIndex.set(idx, next)
            if (lastToolUseIndex === idx) {
              accumulatedInput = next
            }
          }
        }
        if (parsed.type === 'message_delta' && parsed.delta && Object.prototype.hasOwnProperty.call(parsed.delta, 'stop_reason')) {
          const sr = parsed.delta.stop_reason
          if (sr != null) {
            stopReason = sr
          }
        }
        if (parsed.type === 'message_stop') {
          sawMessageStop = true
        }
        if (parsed.type === 'error') {
          const err = new Error(`API error: ${parsed.error && parsed.error.type ? parsed.error.type : 'unknown'}`)
          err.friendlyUserMessage = 'I received an error. Please try your message again.'
          throw err
        }
      }
      catch (e) {
        if (e instanceof SyntaxError) {
          parseErrorCount += 1
          const preview = data.length > 240 ? `${data.slice(0, 240)}…` : data
          console.warn('[claude stream] JSON parse failed (often a split line; buffering should be rare now):', preview)
          return
        }
        throw e
      }
    }
    while (true) {
      if (netSignal.aborted) {
        try {
          reader.cancel()
        }
        catch {
        }
        break
      }
      const result = await reader.read()
      if (result.done) {
        break
      }
      lineBuffer += decoder.decode(result.value, { stream: true })
      const parts = lineBuffer.split('\n')
      lineBuffer = parts.pop() ?? ''
      for (let i = 0; i < parts.length; i++) {
        handleSseLine(parts[i])
      }
      if (streamDone) {
        while (true) {
          const drain = await reader.read()
          if (drain.done) {
            break
          }
        }
        break
      }
    }
    if (lineBuffer.length > 0) {
      handleSseLine(lineBuffer)
    }
    try {
      decoder.decode()
    }
    catch {
    }
    const assistantContent = buildAssistantContentFromBlocks(blocksByIndex, toolPartialByIndex)
    const aborted = netSignal.aborted
    emitStreamIssueToMain({
      aborted,
      stopReason,
      textDeltaChars,
      thinkingDeltaChars,
      parseErrorCount,
      hadToolUseStart: toolUseBlock != null,
      sawMessageStop
    })
    return {
      stopReason,
      toolUseBlock,
      accumulatedInput,
      assistantContent,
      textDeltaChars,
      thinkingDeltaChars,
      aborted
    }
  }
  catch (e) {
    if (timedOut && !signal.aborted) {
      emitApiErrorToMain(null, 'Request timed out after 4 minutes.')
      const err = new Error('Anthropic request timed out after 4 minutes (vision or long streams). Try again.')
      err.friendlyUserMessage = 'The request took too long and was stopped. Try a shorter question or try again.'
      throw err
    }
    throw e
  }
  finally {
    clearTimeout(timeoutId)
  }
}

const summarizeToolOutcome = (toolName, toolResultContent) => {
  const textParts = []
  for (let i = 0; i < toolResultContent.length; i++) {
    const block = toolResultContent[i]
    if (block.type === 'text' && block.text) {
      textParts.push(block.text)
    }
  }
  const joined = textParts.join('\n').trim()
  if (toolName === 'captureScreenshot') {
    for (let j = 0; j < toolResultContent.length; j++) {
      if (toolResultContent[j].type === 'image') {
        return { ok: true, error: '' }
      }
    }
    return { ok: false, error: joined || 'screenshot_failed' }
  }
  if (solidworksCommandNames.has(toolName)) {
    try {
      const parsed = JSON.parse(joined)
      if (parsed && parsed.ok === true) {
        return { ok: true, error: '' }
      }
      return { ok: false, error: joined || 'solidworks_command_failed' }
    }
    catch {
      return { ok: false, error: joined || 'solidworks_invalid_json' }
    }
  }
  if (joined.indexOf('Unknown tool:') === 0) {
    return { ok: false, error: joined }
  }
  return { ok: true, error: '' }
}

const emitAgentToolLog = (command, params, toolResultContent) => {
  if (!window.electronAPI || !window.electronAPI.logAgentActivity) {
    return
  }
  const summary = summarizeToolOutcome(command, toolResultContent)
  window.electronAPI.logAgentActivity({
    type: 'tool',
    command,
    params,
    ok: summary.ok,
    error: summary.error
  })
}

const collectToolUsesInOrder = (assistantPayload) => {
  const list = []
  for (let i = 0; i < assistantPayload.length; i++) {
    if (assistantPayload[i].type === 'tool_use') {
      list.push(assistantPayload[i])
    }
  }
  return list
}

const executeTool = async (toolName, toolInput) => {
  if (toolName === 'captureScreenshot') {
    try {
      const result = await window.electronAPI.captureWindow('SOLIDWORKS')
      if (!result) {
        return [{ type: 'text', text: 'SolidWorks window was not found or could not be captured' }]
      }
      if (result.minimized) {
        return [{ type: 'text', text: 'SolidWorks is minimized. Please restore the window and try again.' }]
      }
      return [
        {
          type: 'image',
          source: {
            type: 'base64',
            media_type: result.mediaType || 'image/jpeg',
            data: result.data
          }
        },
        { type: 'text', text: `Image dimensions: ${result.width}x${result.height} pixels` }
      ]
    }
    catch (error) {
      return [{ type: 'text', text: `Screenshot failed: ${error.message}` }]
    }
  }
  if (solidworksCommandNames.has(toolName)) {
    try {
      const result = await window.electronAPI.runSolidWorksCommand({
        name: toolName,
        input: toolInput
      })
      return [
        {
          type: 'text',
          text: typeof result === 'string' ? result : JSON.stringify(result, null, 2)
        }
      ]
    }
    catch (error) {
      return [{ type: 'text', text: `SolidWorks command failed: ${error.message}` }]
    }
  }
  return [{ type: 'text', text: `Unknown tool: ${toolName}` }]
}

const askClaude = async (messages, signal, onChunk, turnPrompt) => {
  if (window.electronAPI && window.electronAPI.logAgentActivity) {
    window.electronAPI.logAgentActivity({
      type: 'turn_start',
      prompt: turnPrompt != null ? String(turnPrompt) : ''
    })
  }
  let currentMessages = messages
  let toolsSucceeded = 0
  let toolsFailed = 0
  let isFirstResponse = true
  while (true) {
    const result = await streamResponse(currentMessages, allTools, signal, onChunk)
    if (signal.aborted || result.aborted) {
      return null
    }
    if (isFirstResponse && window.electronAPI && window.electronAPI.logAgentActivity) {
      window.electronAPI.logAgentActivity({ type: 'response_start' })
      isFirstResponse = false
    }
    const responseTextBlocks = result.assistantContent
      ? result.assistantContent.filter((b) => b.type === 'text' && b.text)
      : []
    if (responseTextBlocks.length > 0 && window.electronAPI && window.electronAPI.logAgentActivity) {
      const responseText = responseTextBlocks.map((b) => b.text).join('\n')
      window.electronAPI.logAgentActivity({ type: 'response_text', text: responseText })
    }
    if (result.stopReason !== 'tool_use') {
      if (window.electronAPI && window.electronAPI.logAgentActivity) {
        window.electronAPI.logAgentActivity({
          type: 'turn_end',
          toolsSucceeded,
          toolsFailed
        })
      }
      const finalAssistantContent = result.assistantContent && result.assistantContent.length > 0
        ? result.assistantContent
        : null
      const newMessages = currentMessages.slice(messages.length)
      if (finalAssistantContent != null) {
        newMessages.push({ role: 'assistant', content: finalAssistantContent })
      }
      return newMessages
    }
    const lastTool = result.toolUseBlock
    if (lastTool == null || !lastTool.name) {
      const err = new Error('Stream ended with tool_use but no tool block was captured')
      err.friendlyUserMessage = 'Something went wrong. Please send your message again.'
      throw err
    }
    let fallbackInput = {}
    try {
      if (result.accumulatedInput && result.accumulatedInput.trim() !== '') {
        fallbackInput = JSON.parse(result.accumulatedInput)
      }
    }
    catch {
      fallbackInput = {}
    }
    const assistantPayload = result.assistantContent && result.assistantContent.length > 0
      ? result.assistantContent
      : [
          {
            type: 'tool_use',
            id: lastTool.id,
            name: lastTool.name,
            input: fallbackInput
          }
        ]
    const toolUses = collectToolUsesInOrder(assistantPayload)
    if (toolUses.length === 0) {
      const err = new Error('Stream ended with tool_use but no tool blocks were found in the assistant message')
      err.friendlyUserMessage = 'Something went wrong. Please send your message again.'
      throw err
    }
    if (window.electronAPI && window.electronAPI.logAgentActivity && toolUses.length > 1) {
      window.electronAPI.logAgentActivity({
        type: 'tool_batch',
        count: toolUses.length,
        names: toolUses.map((t) => t.name).join(', ')
      })
    }
    const toolResultBlocks = []
    for (let t = 0; t < toolUses.length; t++) {
      if (signal.aborted) {
        return null
      }
      const tu = toolUses[t]
      const toolInput = tu.input != null && typeof tu.input === 'object' ? tu.input : {}
      let toolResultContent
      try {
        toolResultContent = await executeTool(tu.name, toolInput)
        emitAgentToolLog(tu.name, toolInput, toolResultContent)
      }
      catch (error) {
        toolResultContent = [{ type: 'text', text: `Tool execution failed: ${error.message}` }]
        emitAgentToolLog(tu.name, toolInput, toolResultContent)
      }
      const summary = summarizeToolOutcome(tu.name, toolResultContent)
      if (summary.ok) {
        toolsSucceeded += 1
      }
      else {
        toolsFailed += 1
      }
      toolResultBlocks.push({
        type: 'tool_result',
        tool_use_id: tu.id,
        content: toolResultContent
      })
    }
    if (signal.aborted) {
      return null
    }
    currentMessages = [
      ...currentMessages,
      {
        role: 'assistant',
        content: assistantPayload
      },
      {
        role: 'user',
        content: toolResultBlocks
      }
    ]
    onChunk('\n\n')
  }
}

export { askClaude }
