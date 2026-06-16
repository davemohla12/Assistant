<script>
  import icon from '$src/assets/icon.png'
  import minimizeIcon from '$src/assets/minimize.png'
  import closeIcon from '$src/assets/close.png'
  import Clickable from '$src/components/Clickable.svelte'

  const minimize = () => {
    window.windowControls.minimize()
  }

  const close = () => {
    window.windowControls.close()
  }
</script>

<div class="header">
  <div class="left">
    <img src={icon} class="icon" alt="Icon" />
    <div class="title">Zenguider</div>
  </div>
</div>

<style>
  .header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    height: 32px;
    background-color: var(--dark);
    color: var(--white);
    -webkit-app-region: drag;
    user-select: none;
  }
  .left {
    display: flex;
    align-items: center;
    margin-left: 15px;
  }
  .icon {
    width: 18px;
    height: 18px;
  }
  .title {
    margin-left: 10px;
    margin-top: 2px;
  }
</style>