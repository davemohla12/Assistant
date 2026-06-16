const propertyFromDef = (def) => {
  if (def.type === 'string') {
    return { type: 'string' }
  }
  if (def.type === 'number') {
    return { type: 'number' }
  }
  if (def.type === 'boolean') {
    return { type: 'boolean' }
  }
  if (def.type === 'array' && def.itemType === 'string') {
    return { type: 'array', items: { type: 'string' } }
  }
  if (def.type === 'array' && def.itemType === 'number') {
    return { type: 'array', items: { type: 'number' } }
  }
  return { type: 'string' }
}

const buildInputSchema = (parameterDefs) => {
  const properties = {}
  const required = []
  for (let i = 0; i < parameterDefs.length; i++) {
    const def = parameterDefs[i]
    properties[def.key] = propertyFromDef(def)
    if (def.required) {
      required.push(def.key)
    }
  }
  const schema = {
    type: 'object',
    properties
  }
  if (required.length > 0) {
    schema.required = required
  }
  return schema
}

const buildSolidworksTools = (commands) => {
  return commands.map((cmd) => {
    return {
      name: cmd.name,
      description: cmd.description,
      input_schema: buildInputSchema(cmd.parameterDefs)
    }
  })
}

export { buildSolidworksTools }