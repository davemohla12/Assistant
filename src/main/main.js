import { mount } from 'svelte'
import '$src/styles/app.css'
import App from '$src/app/App.svelte'

const app = mount(App, {
  target: document.getElementById('app'),
})

export default app
