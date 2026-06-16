import { defineConfig } from 'vite'
import { svelte } from '@sveltejs/vite-plugin-svelte'
import path from 'path'
const config = defineConfig({
  plugins: [svelte()],
  resolve: {
    alias: {
      $src: path.resolve('./src')
    }
  }
})
export { config as default }