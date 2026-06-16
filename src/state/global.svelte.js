import { writable } from 'svelte/store'

const global = writable({
  mode: 'do',
  isWorking: false,
  abortController: null,
  thread: [],
  docType: null,
  docTypeInt: null
})

export { global }