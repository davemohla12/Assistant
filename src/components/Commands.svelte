<script>
  import add from '$src/assets/add.png'
  import history from '$src/assets/history.png'
  import Clickable from '$src/components/Clickable.svelte'
  import History from '$src/components/History.svelte'
  import ToolTip from '$src/components/ToolTip.svelte'
  import { global } from '$src/state/global.svelte'

  let showHistoryMenu = false
  let historyContainer

  const handleHistoryClick = () => {
    showHistoryMenu = true
  }
  
  const handleWindowClick = (event) => {
    if (historyContainer && !historyContainer.contains(event.target)) {
      showHistoryMenu = false
    }
  }

  const handleNewThread = () => {
    $global.thread = []
  }
</script>

<svelte:window on:click={handleWindowClick} />

<div class="container">
  <div class="icon">
    <Clickable on:click={handleNewThread}>
      <img src={add} class="add" alt="Add" />
    </Clickable>
    <ToolTip text="New Thread" />
  </div>
  <div class="historycontainer" bind:this={historyContainer}>
    <div class="icon">
      <Clickable on:click={handleHistoryClick}>
        <img src={history} class="history" alt="History" />
      </Clickable>
      <ToolTip text="Show Chat History" align="right" />
    </div>
    {#if showHistoryMenu}
      <History />
    {/if}
  </div>
</div>

<style>
  .container {
    display: flex;
    align-items: center;
    justify-content: flex-end;
    margin-top: 20px;
    margin-bottom: 10px;
  }
  .icon {
    position: relative;
  }
  .icon:hover :global(.tooltip) {
    opacity: 1;
    transition-delay: 0.5s;

  }
  .add {
    width: 15px;
    height: 15px;
    margin-right: 22px;
  }
  .historycontainer {
    position: relative;
  }
  .history {
    width: 16px;
    height: 16px;
    margin-right: 20px;
  }
</style>