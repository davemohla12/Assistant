<script>
  import redo from '$src/assets/redo.png'
  import Clickable from '$src/components/Clickable.svelte'
  import ToolTip from '$src/components/ToolTip.svelte'
</script>

<div class="container">
  <div class="answer">
   Undone
  </div>
  <div class="option">
    <div class="icon">
      <Clickable>
        <img src={redo} class="redo" alt="Redo" />
      </Clickable>
      <ToolTip text="Redo" align="left" offset="-15" />
    </div>
  </div>
</div>

<style>
  .container {
    margin-left: 20px;
    margin-right: 20px;
    margin-top: 15px;
    }
  .answer {
    line-height: 1.5;
  }
  .option {
    margin-top: 11px;
    margin-left: 2px;
  }
  .icon {
    position: relative;
  }
  .icon:hover :global(.tooltip) {
    opacity: 1;
    transition-delay: 0.5s;
  }
  .redo {
    width: 16px;
    height: 15px;
  }
</style>