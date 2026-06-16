<script>
  import undo from '$src/assets/undo.png'
  import Clickable from '$src/components/Clickable.svelte'
  import ToolTip from '$src/components/ToolTip.svelte'
  import { marked } from 'marked'
  
  export let answer = ''

  let showUndo = false

  $: parsedAnswer = marked.parse(answer)
</script>

{#if answer != ''}
  <div class="container">
    <div class="answer">{@html parsedAnswer}</div>
    {#if showUndo}
      <div class="option">
        <div class="icon">
          <Clickable>
            <img src={undo} class="undo" alt="Undo" />
          </Clickable>
            <ToolTip text="Undo" align="left" offset="-15" />
        </div>
      </div>
    {/if}
  </div>
{/if}

<style>
  .container {
    margin-left: 20px;
    margin-right: 20px;
    margin-bottom: 10px;
    }
  .answer {
    line-height: 1.5;
    overflow-wrap: break-word;
  }
  .option {
    margin-top: 11px;
  }
  .icon {
    position: relative;
  }
  .icon:hover :global(.tooltip) {
    opacity: 1;
    transition-delay: 0.5s;
  }
  .undo {
    width: 16px;
    height: 15px;
  }
  .answer :global(pre) {
    overflow-x: auto;
    white-space: pre;
  }
  .answer :global(h1),
  .answer :global(h2),
  .answer :global(h3) {
    margin: 8px 0 4px 0;
    font-size: 1em;
  }
  .answer :global(p) {
    margin: 4px 0;
  }
  .answer :global(ul),
  .answer :global(ol) {
    margin: 4px 0;
    padding-left: 20px;
  }
  .answer :global(li) {
    margin: 2px 0;
  }
  .answer :global(strong) {
    font-weight: 580;
  }
  .answer :global(code) {
    background-color: var(--gray2);
    padding: 1px 4px;
    border-radius: 3px;
    font-size: 0.9em;
  }
</style>