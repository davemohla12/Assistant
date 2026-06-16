<div class="screen">
  <slot />
</div>

<style>
  .screen {
    width: 100%;
    max-width: 750px;
    margin-left: auto;
    margin-right: auto;
    flex: 1;
    display: flex;
    flex-direction: column;
    overflow: hidden;
  }
</style>