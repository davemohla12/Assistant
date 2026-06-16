<script>
  import attach from '$src/assets/attach.png'
  import submitgray from '$src/assets/submitgray.png'
  import submit from '$src/assets/submit.png'
  import stop from '$src/assets/stop.png'
  import Clickable from '$src/components/Clickable.svelte'
  import ToolTip from '$src/components/ToolTip.svelte'
  import { global } from '$src/state/global.svelte'
  import { askClaude } from '$src/api/claude'
  import { docTypeFromInt } from '$src/commands/commands'

  export let text = ''
  export let submitted = false
  export let placeholder = ''

  let inputText = ''
  let inputElement

  $: canSubmit = inputText.trim() != ''

  const handleModeChange = (newMode) => {
    $global.mode = newMode
  }

  const handleInput = (event) => {
    inputText = event.target.innerText.trim()
    if (inputText == '') {
      event.target.innerHTML = ''
    }
  }

  const handleKeyDown = (event) => {
    if (event.key === 'Enter' && !event.shiftKey) {
      event.preventDefault()
      handleSubmit()
    }
    else if (event.key === 'Escape') {
      if ($global.isWorking) {
        handleStop()
      }
      else {
        inputElement.blur()
      }
    }
  }

  const handlePaste = (event) => {
    event.preventDefault()
    const text = event.clipboardData.getData('text/plain')
    document.execCommand('insertText', false, text)
  }

  const activePayloadFromRunner = (res) => {
    if (!res || typeof res !== 'object') {
      return null
    }
    if (res.data != null && typeof res.data === 'object' && res.data.active != null) {
      return res.data.active
    }
    if (res.active != null) {
      return res.active
    }
    return null
  }

  const handleSubmit = async () => {
    if (inputText.trim() == '') {
      return
    }
    const prompt = inputText.trim()
    inputText = ''
    inputElement.innerHTML = ''
    $global.isWorking = true
    try {
      const activeDoc = await window.electronAPI.runSolidWorksCommand({
        name: 'getActiveDocument',
        input: {}
      })
      const active = activePayloadFromRunner(activeDoc)
      const typeInt = active != null && typeof active.type === 'number' ? active.type : null
      $global.docTypeInt = typeInt
      $global.docType = docTypeFromInt(typeInt)
      console.log('[docType]', {
        docType: $global.docType,
        docTypeInt: $global.docTypeInt,
        runnerOk: activeDoc && activeDoc.ok === true,
        hasActive: active != null
      })
      if (window.electronAPI && window.electronAPI.logAgentActivity) {
        window.electronAPI.logAgentActivity({
          type: 'doc_context',
          docType: $global.docType,
          docTypeInt: $global.docTypeInt,
          runnerOk: activeDoc && activeDoc.ok === true,
          hasActive: active != null
        })
      }
    }
    catch {
      $global.docTypeInt = null
      $global.docType = null
      console.log('[docType]', { docType: null, docTypeInt: null, error: 'getActiveDocument failed' })
      if (window.electronAPI && window.electronAPI.logAgentActivity) {
        window.electronAPI.logAgentActivity({
          type: 'doc_context',
          docType: null,
          docTypeInt: null,
          runnerOk: false,
          hasActive: false,
          error: 'getActiveDocument failed'
        })
      }
    }
    $global.thread = [...$global.thread, { prompt, answer: '', messages: null }]
    const threadIndex = $global.thread.length - 1
    const priorThread = $global.thread.slice(0, threadIndex)
    const historyMessages = priorThread.flatMap(item => {
      if (item.messages != null) {
        return [{ role: 'user', content: item.prompt }, ...item.messages]
      }
      return [
        { role: 'user', content: item.prompt },
        { role: 'assistant', content: item.answer }
      ]
    })
    const messages = [...historyMessages, { role: 'user', content: prompt }]
    $global.abortController = new AbortController()
    $global = $global
    try {
      const newMessages = await askClaude(messages, $global.abortController.signal, (chunk) => {
        $global.thread[threadIndex].answer += chunk
        $global.thread = $global.thread
      }, prompt)
      if (newMessages != null) {
        $global.thread[threadIndex].messages = newMessages
        $global.thread = $global.thread
      }
    }
    catch (error) {
      if (error.name !== 'AbortError') {
        const msg = error && error.friendlyUserMessage
          ? String(error.friendlyUserMessage)
          : 'Something went wrong. Please try again.'
        $global.thread[threadIndex].answer += `\n\n*${msg}*`
        $global.thread = $global.thread
        console.error(error)
      }
    }
    finally {
      $global.isWorking = false
    }
  }

  const handleStop = () => {
    if ($global.abortController) {
      $global.abortController.abort()
    }
    $global.isWorking = false
    $global = $global
  }
</script>

<div class="container">
  <div bind:this={inputElement} class="input" class:submitted={submitted} contenteditable={!submitted ? true : false} role="textbox" tabindex="0" aria-multiline="true" aria-label={placeholder} data-placeholder={placeholder} on:input={handleInput} on:keydown={handleKeyDown} on:paste={handlePaste}>{text}</div>
  {#if !submitted}
    <div class="toolbar">
      <div class="left">
        <button class="mode" class:active={$global.mode == 'do'} on:click={() => {handleModeChange('do')}}>Do</button>
        <button class="mode" class:active={$global.mode == 'ask'} on:click={() => {handleModeChange('ask')}}>Ask</button>
      </div>
      <div class="right">
        <div class="icon">
          <Clickable>
            <img src={attach} class="attach" alt="Attach" />
          </Clickable>
          <ToolTip text="Upload Image" top="30" />
        </div>
        <div class="icon">
          {#if $global.isWorking}
            <Clickable on:click={handleStop}>
              <img src={stop} class="stop" alt="Stop" />
            </Clickable>
          {:else}
            {#if canSubmit}
              <Clickable on:click={handleSubmit}>
                <img src={submit} class="submit" alt="Submit" />
              </Clickable>
            {:else}
              <img src={submitgray} class="submit" alt="Submit" />
            {/if}
          {/if}
          <ToolTip text="Submit Prompt" top="30" align="right" offset="20"/>
        </div>
      </div>
    </div>
  {/if}
</div>

<style>
  .container {
    margin-left: 15px;
    margin-right: 15px;
    background-color: var(--white);
    border: 1px solid var(--gray2);
    border-radius: 5px;
    padding: 10px 12px; 
    margin-bottom: 10px;
  }
  .input {
    min-height: 60px;
    max-height: 200px;
    overflow-y: auto;
    outline: none;
    color: var(--dark);
    line-height: 1.5;
  }
  .input:empty::before {
    content: attr(data-placeholder);
    color: var(--gray3);
    pointer-events: none;
  }
  .submitted {
    min-height: unset;
  }
  .toolbar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    margin-top: 8px;
  }
  .left {
    display: flex;
    border: 1px solid var(--gray2);
    border-radius: 5px;
    overflow: hidden;
  }
  .mode {
    background-color: var(--gray2);
    border: none;
    padding: 3px 20px;
    color: var(--gray3);
    cursor: pointer;
  }
  .mode.active {
    background-color: var(--white);
    color: var(--dark);
  }
  .right {
    display: flex;
    align-items: center;
  }
  .icon {
    position: relative;
  }
  .icon:hover :global(.tooltip) {
    opacity: 1;
    transition-delay: 0.5s;
  }
  .attach {
    width: 18px;
    height: 16px;
    margin-right: 15px;
    margin-top: 2px;
  }
  .stop {
    width: 23px;
    height: 23px;
  }
  .submit {
    width: 23px;
    height: 23px;
  }
</style>