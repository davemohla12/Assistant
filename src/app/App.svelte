<script>
  import TitleBar from '$src/components/TitleBar.svelte'
  import Commands from '$src/components/Commands.svelte'
  import Prompt from '$src/components/Prompt.svelte'
  import Working from '$src/components/Working.svelte' 
  import Answer from '$src/components/Answer.svelte' 
  import Undone from '$src/components/Undone.svelte' 
  import Screen from '$src/components/Screen.svelte'
  import { global } from '$src/state/global.svelte'
  import { afterUpdate } from 'svelte'

  let threadElement
  let pausedAutoScroll = false
  let wasWorking = false

  afterUpdate(() => {
    if ($global.isWorking && !wasWorking) {
      pausedAutoScroll = false
    }
    wasWorking = $global.isWorking
    if (threadElement && $global.isWorking && !pausedAutoScroll) {
      threadElement.scrollTop = threadElement.scrollHeight
    }
  })

  const handleWheel = (event) => {
    if ($global.isWorking && event.deltaY < 0) {
      pausedAutoScroll = true
    }
  }

  const handleScroll = () => {
    if (!$global.isWorking) {
      return
    }
    const distanceFromBottom = threadElement.scrollHeight - threadElement.scrollTop - threadElement.clientHeight
    if (distanceFromBottom <= 10) {
      pausedAutoScroll = false
    }
  }

</script>

<TitleBar />
<Screen>
  <Commands />
  {#if $global.thread.length == 0}
    <Prompt placeholder="How can I help you?" />
  {:else}
    <div class="thread" bind:this={threadElement} on:scroll={handleScroll} on:wheel={handleWheel}>
      {#each $global.thread as item}
        <Prompt submitted={true} text={item.prompt} />
        <Answer answer={item.answer} />
      {/each}
      {#if $global.isWorking}
        <Working />
      {/if}
    </div>
    <div class="footer">
      <Prompt placeholder="Ask a follow-up" />
    </div>
  {/if}
</Screen>

<style>
  .thread {
    flex: 1;
    overflow-y: auto;
    overflow-x: hidden;
  }
  .footer {
    flex-shrink: 0;
    padding-bottom: 10px;
    margin-top: 10px;
  }
</style>