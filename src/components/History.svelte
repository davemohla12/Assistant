<script>
  import Clickable from "$src/components/Clickable.svelte"
</script>

<div class="menu">
  <input class="search" type="text" placeholder="Search history..." on:input={handleInput} />
  <div class="divider"></div>
  <div class="result">Create mounting bracket</div>
  <div class="result">Update M5 holes to M6</div>
  <div class="result">Injection molding prep</div>
  <div class="result">Drawing package creation</div>
  <Clickable>
    <div class="more">more...</div>
  </Clickable>
</div>

<style>
  .menu {
    width: 200px;
    position: absolute;
    top: 30px;
    right: 15px;
    background-color: var(--white);
    border-radius: 5px;
    box-shadow: 0px 4px 5px rgba(0, 0, 0, 0.10);
    z-index: 100;
  }
  .search {
    margin-top: 15px;
    margin-left: 15px;
    margin-right: 15px;
    margin-bottom: 10px;
    border: none;
    outline: none;
    background: transparent;
  }
  .search::placeholder {
    color: var(--gray3);
  }
  .divider {
    border-bottom: 1px solid var(--gray2);
    margin-bottom: 10px;
  }
  .result {
    margin-left: 15px;
    margin-right: 15px;
    margin-bottom: 15px;
  }
  .more {
    margin-left: 15px;
    margin-right: 15px;
    margin-bottom: 15px;
  }
  
</style>