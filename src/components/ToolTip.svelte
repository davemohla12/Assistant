<script>
  export let text = ''
  export let top = 25
  export let align = 'center'
  export let offset = 0
</script>

<div class="tooltip" class:right={align === 'right'} class:left={align === 'left'} style="top: {top}px; --offset: {offset}px">{text}</div>

<style>
  .tooltip {
    position: absolute;
    z-index: 100;
    left: 50%;
    transform: translateX(-50%);
    background-color: var(--dark);
    color: var(--white);
    padding: 4px 8px;
    border-radius: 4px;
    white-space: nowrap;
    pointer-events: none;
    opacity: 0;
    transition: opacity 0.15s ease;
  }
  .left {
    left: calc(0px + var(--offset, 0px));
    transform: none;
  }
  .right {
    left: auto;
    right: calc(0px - var(--offset, 0px));
    transform: none;
  }
</style>

