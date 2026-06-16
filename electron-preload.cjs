const { contextBridge, ipcRenderer } = require('electron')

contextBridge.exposeInMainWorld('electronAPI', {
  captureWindow: async (name) => await ipcRenderer.invoke('capture-window', name),
  runSolidWorksCommand: async (payload) => await ipcRenderer.invoke('solidworks-command', payload),
  logAgentActivity: (payload) => ipcRenderer.send('agent-activity-log', payload)
})