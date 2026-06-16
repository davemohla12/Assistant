const solidworksCommands = [
  // ── Application & Document ────────────────────────────────────────────────
  {
    name: 'openDocument',
    context: ['part', 'assembly', 'drawing'],
    description: 'Open an existing SolidWorks file from disk.',
    parameterDefs: [
      { key: 'filePath', type: 'string', required: true },
      { key: 'readOnly', type: 'boolean', required: false },
    ],
  },
  {
    name: 'newPart',
    context: ['part', 'assembly', 'drawing'],
    description: 'Create a new empty part document.',
    parameterDefs: [],
  },
  {
    name: 'newAssembly',
    context: ['part', 'assembly', 'drawing'],
    description: 'Create a new empty assembly document.',
    parameterDefs: [],
  },
  {
    name: 'newDrawing',
    context: ['part', 'assembly', 'drawing'],
    description: 'Create a new drawing document.',
    parameterDefs: [
      { key: 'templatePath', type: 'string', required: false },
    ],
  },
  {
    name: 'saveDocument',
    context: ['part', 'assembly', 'drawing'],
    description: 'Save the active document to its current file path. Only works if the document has previously been saved — if the document is new and has never been saved, use saveDocumentAs with a full absolute file path first.',
    parameterDefs: [],
  },
  {
    name: 'saveDocumentAs',
    context: ['part', 'assembly', 'drawing'],
    description: 'Save the active document to a new file path. filePath must include the filename and extension. Use %DESKTOP% for the desktop, %DOCUMENTS% for the documents folder, or provide a full absolute path. Examples: "%DESKTOP%\\MyPart.sldprt", "%DOCUMENTS%\\MyPart.sldprt", "C:\\Projects\\MyPart.sldprt". Use this before saveDocument when saving a new part for the first time.',
    parameterDefs: [
      { key: 'filePath', type: 'string', required: true },
    ],
  },
  {
    name: 'closeDocument',
    context: ['part', 'assembly', 'drawing'],
    description: 'Close the active document.',
    parameterDefs: [
      { key: 'saveFirst', type: 'boolean', required: false },
    ],
  },
  {
    name: 'closeAllDocuments',
    context: ['part', 'assembly', 'drawing'],
    description: 'Close all open SolidWorks documents.',
    parameterDefs: [],
  },
  {
    name: 'getActiveDocument',
    context: ['part', 'assembly', 'drawing'],
    description: 'Return title, path, and type of the active document.',
    parameterDefs: [],
  },
  {
    name: 'getOpenDocuments',
    context: ['part', 'assembly', 'drawing'],
    description: 'Return a list of all currently open SolidWorks documents.',
    parameterDefs: [],
  },
  {
    name: 'activateDocument',
    context: ['part', 'assembly', 'drawing'],
    description: 'Switch the active context to a different open document by title or file path.',
    parameterDefs: [
      { key: 'titleOrPath', type: 'string', required: true },
    ],
  },
  {
    name: 'getSolidWorksVersion',
    context: ['part', 'assembly', 'drawing'],
    description: 'Return the installed SolidWorks version and build number.',
    parameterDefs: [],
  },
  {
    name: 'exportFile',
    context: ['part', 'assembly', 'drawing'],
    description: 'Export the active document to STL, STEP, IGES, PDF, DXF, DWG, or Parasolid.',
    parameterDefs: [
      { key: 'filePath', type: 'string', required: true },
      { key: 'format', type: 'string', required: true },
    ],
  },

  // ── Document State ────────────────────────────────────────────────────────
  {
    name: 'getDocumentInfo',
    context: ['part', 'assembly', 'drawing'],
    description: 'Return title, path, type, and modification status of the active document.',
    parameterDefs: [],
  },
  {
    name: 'rebuild',
    context: ['part', 'assembly', 'drawing'],
    description: 'Force a full rebuild of the active model.',
    parameterDefs: [],
  },
  {
    name: 'undo',
    context: ['part', 'assembly', 'drawing'],
    description: 'Undo the last one or more operations.',
    parameterDefs: [
      { key: 'steps', type: 'number', required: false },
    ],
  },
  {
    name: 'redo',
    context: ['part', 'assembly', 'drawing'],
    description: 'Redo the last undone operation.',
    parameterDefs: [
      { key: 'steps', type: 'number', required: false },
    ],
  },
  {
    name: 'getSelectionCount',
    context: ['part', 'assembly', 'drawing'],
    description: 'Return the number of currently selected entities.',
    parameterDefs: [],
  },
  {
    name: 'getSelectedEntities',
    context: ['part', 'assembly', 'drawing'],
    description: 'Return a list of all currently selected entities with their names and types.',
    parameterDefs: [],
  },

  // ── View & Display ────────────────────────────────────────────────────────
  {
    name: 'setView',
    context: ['part', 'assembly', 'drawing'],
    description: 'Set view orientation: isometric, front, top, right, back, bottom, left, trimetric, or dimetric.',
    parameterDefs: [
      { key: 'viewName', type: 'string', required: true },
    ],
  },
  {
    name: 'zoomToFit',
    context: ['part', 'assembly', 'drawing'],
    description: 'Zoom and pan to fit the entire model in the viewport.',
    parameterDefs: [],
  },
  {
    name: 'zoomToSelection',
    context: ['part', 'assembly', 'drawing'],
    description: 'Zoom to fit the currently selected entities.',
    parameterDefs: [],
  },
  {
    name: 'setDisplayMode',
    context: ['part', 'assembly'],
    description: 'Set display style: shaded, wireframe, hiddenLinesRemoved, or shadedWithEdges.',
    parameterDefs: [
      { key: 'mode', type: 'string', required: true },
    ],
  },
  {
    name: 'rotateTo',
    context: ['part', 'assembly'],
    description: 'Rotate the model view to exact X, Y, Z angles in degrees.',
    parameterDefs: [
      { key: 'angleX', type: 'number', required: true },
      { key: 'angleY', type: 'number', required: true },
      { key: 'angleZ', type: 'number', required: true },
    ],
  },
  {
    name: 'getViewOrientation',
    context: ['part', 'assembly', 'drawing'],
    description: 'Return the current view orientation angles.',
    parameterDefs: [],
  },
  {
    name: 'setBackgroundColor',
    context: ['part', 'assembly'],
    description: 'Set the viewport background color using RGB values (0-255).',
    parameterDefs: [
      { key: 'r', type: 'number', required: true },
      { key: 'g', type: 'number', required: true },
      { key: 'b', type: 'number', required: true },
    ],
  },
  {
    name: 'showSection',
    context: ['part', 'assembly'],
    description: 'Create a section view cut at a plane with an offset. plane: reference plane name e.g. "Front Plane". offset: distance in meters from the plane to the cut — to cut through the middle of a part, use half the part dimension in the plane\'s normal direction (e.g. for a 40mm tall block cut by Front Plane at its midpoint, offset = 0.02). Positive offset moves the cut in the plane\'s positive normal direction.',
    parameterDefs: [
      { key: 'plane', type: 'string', required: true },
      { key: 'offset', type: 'number', required: true },
    ],
  },
  {
    name: 'clearSection',
    context: ['part', 'assembly'],
    description: 'Remove the active section cut and restore the full model view. Use after showSection to return to the complete model.',
    parameterDefs: [],
  },
  {
    name: 'saveNamedView',
    context: ['part', 'assembly', 'drawing'],
    description: 'Save the current viewport orientation as a named view for later recall with setView.',
    parameterDefs: [
      { key: 'viewName', type: 'string', required: true },
    ],
  },

  // ── Sketch Management  ─────────────────────────────────────────
  {
    name: 'newSketch',
    context: 'part',
    description: 'Open a new sketch on a specified plane or face. Plane names must include the word Plane: "Front Plane", "Top Plane", "Right Plane". Also accepts user-created plane names from createOffsetPlane or other reference geometry commands. Returns the sketch coordinate system: sketchOriginX/Y/Z is where the world origin maps to in sketch space, axisXx/y/z and axisYx/y/z are the world directions of the sketch X and Y axes. Use these to convert any world coordinate (wx, wy, wz) to sketch coordinates: sketchX = (wx-originX)*axisXx + (wy-originY)*axisXy + (wz-originZ)*axisXz, sketchY = (wx-originX)*axisYx + (wy-originY)*axisYy + (wz-originZ)*axisYz. For 3D sketches use new3DSketch.',
    parameterDefs: [
      { key: 'plane', type: 'string', required: true },
    ],
  },
  {
    name: 'new3DSketch',
    context: 'part',
    description: 'Open a new 3D sketch not constrained to a plane.',
    parameterDefs: [],
  },
  {
    name: 'newSketchOnSelectedFace',
    context: 'part',
    description: 'Open a new sketch on the currently selected face. Requires a face to be selected first using selectFace. Returns: faceCentroidX/Y — center of the face in local sketch coordinates (use as center point for drawing commands); extrudeDirX/Y/Z — the world direction an extrusion from this face will go (CRITICAL: verify this matches your intended extrusion direction before drawing — if it does not match, select a different face or use a reference plane instead); axisXx/y/z and axisYx/y/z — world directions of the sketch X and Y axes, use these to convert world coordinates to sketch coordinates using: sketchX = (wx-cx)*axisXx + (wy-cy)*axisXy + (wz-cz)*axisXz, sketchY = (wx-cx)*axisYx + (wy-cy)*axisYy + (wz-cz)*axisYz.',
    parameterDefs: [],
  },
  {
    name: 'exitSketch',
    context: 'part',
    description: 'Exit the active sketch and return to part editing mode.',
    parameterDefs: [],
  },
  {
    name: 'getActiveSketch',
    context: 'part',
    description: 'Return the name and status of the currently active sketch.',
    parameterDefs: [],
  },
  {
    name: 'getSketchStatus',
    context: 'part',
    description: 'Return whether a sketch is fully defined, under defined, or over defined.',
    parameterDefs: [
      { key: 'sketchName', type: 'string', required: true },
    ],
  },
  {
    name: 'editSketch',
    context: 'part',
    description: 'Open an existing sketch for editing.',
    parameterDefs: [
      { key: 'sketchName', type: 'string', required: true },
    ],
  },
  {
    name: 'deleteSketch',
    context: 'part',
    description: 'Permanently delete a sketch from the feature tree by name.',
    parameterDefs: [
      { key: 'sketchName', type: 'string', required: true },
    ],
  },
  {
    name: 'listSketches',
    context: 'part',
    description: 'Return all sketches in the active part with their names and status. Use before editSketch or getSketchStatus when sketch names are unknown.',
    parameterDefs: [],
  },

  // ── Sketch Geometry  ───────────────────────────────────────────
  {
    name: 'drawLine',
    context: 'part',
    description: 'Draw a straight line between two points in the active sketch.',
    parameterDefs: [
      { key: 'x1', type: 'number', required: true },
      { key: 'y1', type: 'number', required: true },
      { key: 'x2', type: 'number', required: true },
      { key: 'y2', type: 'number', required: true },
    ],
  },
  {
    name: 'drawPolyline',
    context: 'part',
    description: 'Draw a series of connected lines as a single closed or open profile in the active sketch. points: flat array [x1,y1, x2,y2, ...] in meters. closed: true to automatically connect the last point back to the first point, creating a closed profile ready for extrusion. Use this instead of multiple drawLine calls for any complex profile shape (L, T, U, C, etc.) to guarantee a clean connected profile with no gaps or extra geometry.',
    parameterDefs: [
      { key: 'points', type: 'array', itemType: 'number', required: true },
      { key: 'closed', type: 'boolean', required: false },
    ],
  },
  {
    name: 'drawCenterLine',
    context: 'part',
    description: 'Draw a construction centerline for symmetry or revolve axis. Not solid geometry.',
    parameterDefs: [
      { key: 'x1', type: 'number', required: true },
      { key: 'y1', type: 'number', required: true },
      { key: 'x2', type: 'number', required: true },
      { key: 'y2', type: 'number', required: true },
    ],
  },
  {
    name: 'drawRectangle',
    context: 'part',
    description: 'Draw a rectangle by two opposite corner points.',
    parameterDefs: [
      { key: 'x1', type: 'number', required: true },
      { key: 'y1', type: 'number', required: true },
      { key: 'x2', type: 'number', required: true },
      { key: 'y2', type: 'number', required: true },
    ],
  },
  {
    name: 'drawCenterRectangle',
    context: 'part',
    description: 'Draw a rectangle from a center point with width and height. Use when the rectangle must be centered at a specific point.',
    parameterDefs: [
      { key: 'xc', type: 'number', required: true },
      { key: 'yc', type: 'number', required: true },
      { key: 'width', type: 'number', required: true },
      { key: 'height', type: 'number', required: true },
    ],
  },
  {
    name: 'drawCircle',
    context: 'part',
    description: 'Draw a circle by center point and radius.',
    parameterDefs: [
      { key: 'xc', type: 'number', required: true },
      { key: 'yc', type: 'number', required: true },
      { key: 'radius', type: 'number', required: true },
    ],
  },
  {
    name: 'drawArc',
    context: 'part',
    description: 'Draw an arc by center, start point, end point, and direction.',
    parameterDefs: [
      { key: 'xc', type: 'number', required: true },
      { key: 'yc', type: 'number', required: true },
      { key: 'x1', type: 'number', required: true },
      { key: 'y1', type: 'number', required: true },
      { key: 'x2', type: 'number', required: true },
      { key: 'y2', type: 'number', required: true },
      { key: 'direction', type: 'number', required: true },
    ],
  },
  {
    name: 'drawPolygon',
    context: 'part',
    description: 'Draw a regular polygon by center, radius, number of sides, inscribed or circumscribed.',
    parameterDefs: [
      { key: 'xc', type: 'number', required: true },
      { key: 'yc', type: 'number', required: true },
      { key: 'radius', type: 'number', required: true },
      { key: 'sides', type: 'number', required: true },
      { key: 'inscribed', type: 'boolean', required: true },
    ],
  },
  {
    name: 'drawSlot',
    context: 'part',
    description: 'Draw an elongated slot shape between two points with a specified width.',
    parameterDefs: [
      { key: 'x1', type: 'number', required: true },
      { key: 'y1', type: 'number', required: true },
      { key: 'x2', type: 'number', required: true },
      { key: 'y2', type: 'number', required: true },
      { key: 'width', type: 'number', required: true },
    ],
  },
  {
    name: 'drawEllipse',
    context: 'part',
    description: 'Draw an ellipse by center and major and minor radii.',
    parameterDefs: [
      { key: 'xc', type: 'number', required: true },
      { key: 'yc', type: 'number', required: true },
      { key: 'majorRadius', type: 'number', required: true },
      { key: 'minorRadius', type: 'number', required: true },
    ],
  },
  {
    name: 'drawSpline',
    context: 'part',
    description: 'Draw a spline through a series of points for freeform curves.',
    parameterDefs: [
      { key: 'points', type: 'array', itemType: 'number', required: true },
    ],
  },
  {
    name: 'drawPoint',
    context: 'part',
    description: 'Place a sketch point at specified coordinates.',
    parameterDefs: [
      { key: 'x', type: 'number', required: true },
      { key: 'y', type: 'number', required: true },
    ],
  },

  // ── Sketch Tools  ──────────────────────────────────────────────
  {
    name: 'trimEntity',
    context: 'part',
    description: 'Trim a sketch entity at a click location.',
    parameterDefs: [
      { key: 'x', type: 'number', required: true },
      { key: 'y', type: 'number', required: true },
    ],
  },
  {
    name: 'extendEntity',
    context: 'part',
    description: 'Extend a sketch entity to meet another entity.',
    parameterDefs: [
      { key: 'x', type: 'number', required: true },
      { key: 'y', type: 'number', required: true },
    ],
  },
  {
    name: 'offsetEntities',
    context: 'part',
    description: 'Offset selected sketch entities by a distance.',
    parameterDefs: [
      { key: 'offset', type: 'number', required: true },
      { key: 'bothDirections', type: 'boolean', required: false },
    ],
  },
  {
    name: 'convertEntities',
    context: 'part',
    description: 'Project model edges onto the active sketch as sketch geometry.',
    parameterDefs: [],
  },
  {
    name: 'intersectEntities',
    context: 'part',
    description: 'Project the intersection of 3D model geometry with the active sketch plane as sketch entities. Use to capture a cross-section of existing geometry in a sketch.',
    parameterDefs: [
      { key: 'entityNames', type: 'array', itemType: 'string', required: true },
    ],
  },
  {
    name: 'mirrorEntities',
    context: 'part',
    description: 'Mirror selected sketch entities about a centerline. Use for adding symmetric detail to an existing closed profile (e.g. mirroring a slot or cutout). Do not use to construct the main closed profile itself — always draw the full outline as a single closed drawPolyline instead, since mirroring half a profile creates overlapping lines at the mirror axis that prevent extrusion.',
    parameterDefs: [
      { key: 'mirrorLine', type: 'string', required: true },
    ],
  },
  {
    name: 'addRelation',
    context: 'part',
    description: 'Add a geometric relation between sketch entities: parallel, perpendicular, coincident, tangent, equal, etc.',
    parameterDefs: [
      { key: 'entityNames', type: 'array', itemType: 'string', required: true },
      { key: 'relationType', type: 'string', required: true },
    ],
  },
  {
    name: 'addDimension',
    context: 'part',
    description: 'Add a driving dimension to a sketch entity at a specified value.',
    parameterDefs: [
      { key: 'entityName', type: 'string', required: true },
      { key: 'value', type: 'number', required: true },
      { key: 'x', type: 'number', required: false },
      { key: 'y', type: 'number', required: false },
    ],
  },
  {
    name: 'fullyDefineSketch',
    context: 'part',
    description: 'Automatically add relations and dimensions to fully constrain the active sketch.',
    parameterDefs: [],
  },
  {
    name: 'deleteSketchEntity',
    context: 'part',
    description: 'Delete a sketch entity by its entity name returned from a draw command. Always use the entityName value from the drawCircle, drawLine, drawArc, etc. response — do not guess the name. For multi-segment shapes (rectangle, polyline, slot), pass individual names from the entityNames array.',
    parameterDefs: [
      { key: 'entityName', type: 'string', required: true },
    ],
  },
  {
    name: 'moveEntities',
    context: 'part',
    description: 'Translate selected sketch entities by a delta X and Y.',
    parameterDefs: [
      { key: 'entityNames', type: 'array', itemType: 'string', required: true },
      { key: 'dx', type: 'number', required: true },
      { key: 'dy', type: 'number', required: true },
    ],
  },
  {
    name: 'scaleEntities',
    context: 'part',
    description: 'Scale selected sketch entities by a factor about an optional center point.',
    parameterDefs: [
      { key: 'entityNames', type: 'array', itemType: 'string', required: true },
      { key: 'scaleFactor', type: 'number', required: true },
      { key: 'xc', type: 'number', required: false },
      { key: 'yc', type: 'number', required: false },
    ],
  },
  {
    name: 'rotateEntities',
    context: 'part',
    description: 'Rotate selected sketch entities by an angle about an optional center point.',
    parameterDefs: [
      { key: 'entityNames', type: 'array', itemType: 'string', required: true },
      { key: 'angle', type: 'number', required: true },
      { key: 'xc', type: 'number', required: false },
      { key: 'yc', type: 'number', required: false },
    ],
  },

  // ── Extrude ───────────────────────────────────────────────────
  {
    name: 'extrudeBoss',
    context: 'part',
    description: 'Extrude the active sketch to add material. depth: extrusion depth in meters. midPlane: true to extrude equally in both directions from the sketch plane (total depth = depth, split 50/50) — use this when the feature should be centered on its sketch plane. direction: true to flip the extrusion direction. For through-all use extrudeBossThroughAll. Returns the bounding box of the resulting solid body (minX/Y/Z, maxX/Y/Z in meters) — use these world coordinates to position subsequent features without guessing.',
    parameterDefs: [
      { key: 'depth', type: 'number', required: true },
      { key: 'midPlane', type: 'boolean', required: false },
      { key: 'direction', type: 'boolean', required: false },
      { key: 'endCondition', type: 'string', required: false },
    ],
  },
  {
    name: 'extrudeCut',
    context: 'part',
    description: 'Extrude the active sketch to remove material. Use throughAll: true to cut through the entire part — this is the correct way to create through-holes and bores from a sketch profile. Do NOT use depth equal to part height as a substitute for throughAll. direction: true = reverse cut direction. Pass sketchName (from the exitSketch result) so the profile is re-selected before cutting.',
    parameterDefs: [
      { key: 'depth', type: 'number', required: false },
      { key: 'throughAll', type: 'boolean', required: false },
      { key: 'direction', type: 'boolean', required: false },
      { key: 'endCondition', type: 'string', required: false },
      { key: 'sketchName', type: 'string', required: false },
    ],
  },
  {
    name: 'extrudeBossBothDirections',
    context: 'part',
    description: 'Extrude the active sketch in both directions simultaneously with independent depths.',
    parameterDefs: [
      { key: 'depth1', type: 'number', required: true },
      { key: 'depth2', type: 'number', required: true },
    ],
  },
  {
    name: 'extrudeBossThroughAll',
    context: 'part',
    description: 'Extrude the active sketch through the entire model. Use when no specific depth is given.',
    parameterDefs: [
      { key: 'direction', type: 'boolean', required: false },
    ],
  },
  {
    name: 'extrudeBossThinWall',
    context: 'part',
    description: 'Extrude an open sketch profile as a thin-walled feature with a specified wall thickness. Use for brackets, channels, or sheet-like features from open profiles.',
    parameterDefs: [
      { key: 'depth', type: 'number', required: true },
      { key: 'thickness', type: 'number', required: true },
      { key: 'direction', type: 'boolean', required: false },
    ],
  },
  {
    name: 'extrudeBossToSurface',
    context: 'part',
    description: 'Extrude the active sketch up to a specified surface or face rather than a fixed depth. To identify the correct face: (1) call captureScreenshot and observe the world axes shown in the viewport corner — the axes tell you which direction is X, Y, Z; (2) visually identify which face of the target feature the extrusion should stop at; (3) determine that face\'s normal from the axis orientation — e.g. if the top face points in the same direction as the Y axis arrow, its normal is faceNormalY: 1; (4) confirm by calling getFaces and matching the visual reasoning to the normalX/Y/Z values. surfaceName: the featureName from getFaces. faceNormalX/Y/Z: the exact normal values of the target face. The target face is the face the extrusion stops at, not the face the sketch is on.',    
    parameterDefs: [
      { key: 'surfaceName', type: 'string', required: true },
      { key: 'faceNormalX', type: 'number', required: true },
      { key: 'faceNormalY', type: 'number', required: true },
      { key: 'faceNormalZ', type: 'number', required: true },
      { key: 'direction', type: 'boolean', required: false },
    ],
  },
  {
    name: 'extrudeCutToSurface',
    context: 'part',
    description: 'Extrude the active sketch as a cut up to a specified surface rather than a fixed depth. To identify the correct face: (1) call captureScreenshot and observe the world axes shown in the viewport corner — the axes tell you which direction is X, Y, Z; (2) visually identify which face of the target feature the cut should stop at; (3) determine that face\'s normal from the axis orientation — e.g. if the bottom face points opposite to the Y axis arrow, its normal is faceNormalY: -1; (4) confirm by calling getFaces and matching the visual reasoning to the normalX/Y/Z values. surfaceName: the featureName from getFaces. faceNormalX/Y/Z: the exact normal values of the target face. The target face is the face the cut stops at, not the face the sketch is on.',
    parameterDefs: [
      { key: 'surfaceName', type: 'string', required: true },
      { key: 'faceNormalX', type: 'number', required: true },
      { key: 'faceNormalY', type: 'number', required: true },
      { key: 'faceNormalZ', type: 'number', required: true },
      { key: 'direction', type: 'boolean', required: false },
    ],
  },
  {
    name: 'extrudeBossWithDraft',
    context: 'part',
    description: 'Extrude the active sketch to a specified depth with a draft angle applied to the walls. Use for injection-molded or cast parts.',
    parameterDefs: [
      { key: 'depth', type: 'number', required: true },
      { key: 'draftAngle', type: 'number', required: true },
      { key: 'direction', type: 'boolean', required: false },
    ],
  },

  // ── Revolve ───────────────────────────────────────────────────
  {
    name: 'revolveBoss',
    context: 'part',
    description: 'Revolve the active sketch around a centerline axis to add material. The sketch must have a centerline (construction geometry line) as the rotation axis and a closed profile on one side of it. Always pass axis: "centerLine". angle: degrees of revolution, typically 360 for a full revolve. CRITICAL SKETCH RULES: (1) Draw the centerline first, longer than the profile in both directions. (2) The profile must represent the full cross-section of the solid — imagine slicing the final 3D part through its axis and tracing the outline of the solid material on one side. (3) Use drawPolyline with closed:true. (4) The profile must be fully closed with no self-intersections — do not include points on the centerline axis within the profile boundary, as the closed:true connection will create a crossing line.',
    parameterDefs: [
      { key: 'angle', type: 'number', required: true },
      { key: 'axis', type: 'string', required: true },
      { key: 'direction', type: 'boolean', required: false },
    ],
  },
  {
    name: 'revolveCut',
    context: 'part',
    description: 'Revolve the active sketch around a centerline axis to remove material. The sketch must have a centerline (construction geometry line) as the rotation axis and a closed profile on one side of it. Always pass axis: "centerLine". Apply the same sketch rules as revolveBoss — the profile must be fully closed and include the edge along the rotation axis. angle: degrees of revolution, typically 360 for a full cut.',
    parameterDefs: [
      { key: 'angle', type: 'number', required: true },
      { key: 'axis', type: 'string', required: true },
      { key: 'direction', type: 'boolean', required: false },
    ],
  },
  {
    name: 'revolveBossThinWall',
    context: 'part',
    description: 'Revolve an open sketch profile around a centerline axis as a thin-walled feature. Use for tubes, pipes, or hollow turned parts. The sketch must have a centerline (construction geometry line) as the rotation axis. Always pass axis: "centerLine". Unlike revolveBoss, the profile does NOT need to be closed — draw only the outer path (e.g. a single line for a tube). thickness: wall thickness in meters.',
    parameterDefs: [
      { key: 'angle', type: 'number', required: true },
      { key: 'axis', type: 'string', required: true },
      { key: 'thickness', type: 'number', required: true },
      { key: 'direction', type: 'boolean', required: false },
    ],
  },
  {
    name: 'revolveBossBothDirections',
    context: 'part',
    description: 'Revolve the active sketch in both directions from the sketch plane by independent angles. The sketch must have a centerline (construction geometry line) as the rotation axis and a closed profile. Always pass axis: "centerLine". Apply the same sketch rules as revolveBoss. angle1: degrees in the first direction, angle2: degrees in the second direction.',
    parameterDefs: [
      { key: 'angle1', type: 'number', required: true },
      { key: 'angle2', type: 'number', required: true },
      { key: 'axis', type: 'string', required: true },
    ],
  },

  // ── Holes  ─────────────────────────────────────────────────────
  {
    name: 'simpleHole',
    context: 'part',
    description: 'Create a simple cylindrical hole by diameter and depth. Pass faceName (the featureName returned by getFaces) and optionally faceNormalX/Y/Z to select the face automatically — no pre-selection needed. For threaded or standard holes use holeWizard.',
    parameterDefs: [
      { key: 'diameter', type: 'number', required: true },
      { key: 'depth', type: 'number', required: true },
      { key: 'faceName', type: 'string', required: false },
      { key: 'faceNormalX', type: 'number', required: false },
      { key: 'faceNormalY', type: 'number', required: false },
      { key: 'faceNormalZ', type: 'number', required: false },
      { key: 'throughAll', type: 'boolean', required: false },
    ],
  },
  {
    name: 'holeWizard',
    context: 'part',
    description: 'Create a single standard hole at the face centroid using Hole Wizard. Always call getFaces first to identify the target face, then provide both faceName (the featureName from getFaces) AND faceNormalX/Y/Z (the exact normalX/Y/Z values from getFaces) — both are required together to uniquely identify the correct face. Use holeWizardAtPoints instead when hole positions are known. type: "hole" = simple clearance hole, "counterbore" = counterbore recess, "countersink" = countersink recess, "tap" = tapped hole with threads. size: e.g. M4, M6, M8. throughAll: required — pass true for through-holes, false for blind holes. depth: required when throughAll is false — the hole depth in meters; ignored when throughAll is true. type: "tap" creates a fully specified tapped hole including thread representation — do NOT add a cosmetic thread afterward. Clearance holes support M1–M150. Tapped holes support M1.6–M64. Counterbore supported sizes (GB standard): M1.6, M2, M2.5, M3, M3.5, M4, M5, M6, M8, M10, M12, M14, M16, M18, M20, M22, M24, M27, M30, M33, M36, M39, M42, M45, M48, M52, M56, M60, M64. Countersink supported sizes: M1.6, M2, M2.5, M3, M4, M5, M6, M8, M10. IMPORTANT: for non-standard hole diameters use newSketch + drawCircle + exitSketch + extrudeCut with throughAll:true instead.',
    parameterDefs: [
      { key: 'type', type: 'string', required: true },
      { key: 'standard', type: 'string', required: false },
      { key: 'size', type: 'string', required: true },
      { key: 'throughAll', type: 'boolean', required: true },
      { key: 'depth', type: 'number', required: false },
      { key: 'faceName', type: 'string', required: true },
      { key: 'faceNormalX', type: 'number', required: true },
      { key: 'faceNormalY', type: 'number', required: true },
      { key: 'faceNormalZ', type: 'number', required: true },
    ],
  },
  {
    name: 'holeWizardAtPoints',
    context: 'part',
    description: 'Create one or more standard holes at exact XY coordinates in a single call. Always prefer this over holeWizard when hole positions are known. Always call getFaces first to identify the target face, then provide both faceName (the featureName from getFaces) AND faceNormalX/Y/Z (the exact normalX/Y/Z values from getFaces) — both are required together to uniquely identify the correct face. points: flat array [x1,y1,x2,y2,...] in face-local sketch coordinates — NOT world coordinates. The response returns faceCentroidX and faceCentroidY — the face center in local sketch coordinates. Always pass dummy points first (e.g. [0,0]), read faceCentroidX/Y from the response, then immediately call holeWizardAtPoints again with the correct positions offset from that centroid. For example to place a hole 50mm left of center: x = faceCentroidX - 0.05. type: "hole" = simple clearance hole, "counterbore" = counterbore recess, "countersink" = countersink recess, "tap" = tapped hole with threads. size: e.g. M4, M6, M8. throughAll: required — pass true for through-holes, false for blind holes. depth: required when throughAll is false. type: "tap" creates a fully specified tapped hole — do NOT add a cosmetic thread afterward. Clearance holes support M1–M150. Tapped holes support M1.6–M64. Counterbore supported sizes (GB standard): M1.6, M2, M2.5, M3, M3.5, M4, M5, M6, M8, M10, M12, M14, M16, M18, M20, M22, M24, M27, M30, M33, M36, M39, M42, M45, M48, M52, M56, M60, M64. Countersink supported sizes: M1.6, M2, M2.5, M3, M4, M5, M6, M8, M10. IMPORTANT: for non-standard hole diameters use newSketch + drawCircle + exitSketch + extrudeCut with throughAll:true instead.',
    parameterDefs: [
      { key: 'type', type: 'string', required: true },
      { key: 'standard', type: 'string', required: false },
      { key: 'size', type: 'string', required: true },
      { key: 'throughAll', type: 'boolean', required: true },
      { key: 'depth', type: 'number', required: false },
      { key: 'faceName', type: 'string', required: true },
      { key: 'faceNormalX', type: 'number', required: true },
      { key: 'faceNormalY', type: 'number', required: true },
      { key: 'faceNormalZ', type: 'number', required: true },
      { key: 'points', type: 'array', itemType: 'number', required: true },
    ],
  },
  {
    name: 'addExternalThread',
    context: 'part',
    description: 'Add an external cosmetic thread to a cylindrical feature. Only use for external threads on cylindrical bosses or shafts — for internal tapped holes with threads use holeWizard with type: "tap" instead. To use, pass featureName to identify the cylindrical boss or shaft — no pre-selection needed; the face is selected automatically. size: e.g. M3, M6, M8. depth: thread depth in meters.',
    parameterDefs: [
      { key: 'size', type: 'string', required: true },
      { key: 'depth', type: 'number', required: true },
      { key: 'featureName', type: 'string', required: false },
    ],
  },
  {
    name: 'simpleHoleAtPoint',
    context: 'part',
    description: 'Create a plain cylindrical hole at a specific XY coordinate. For counterbore, countersink, or threaded holes use holeWizardAtPoints instead. faceName + faceNormalX/Y/Z select the face automatically — safe to call in a batch without re-selecting the face between calls.',
    parameterDefs: [
      { key: 'x', type: 'number', required: true },
      { key: 'y', type: 'number', required: true },
      { key: 'faceName', type: 'string', required: true },
      { key: 'faceNormalX', type: 'number', required: false },
      { key: 'faceNormalY', type: 'number', required: false },
      { key: 'faceNormalZ', type: 'number', required: false },
      { key: 'diameter', type: 'number', required: true },
      { key: 'depth', type: 'number', required: true },
      { key: 'throughAll', type: 'boolean', required: false },
    ],
  },

  // ── Form Features  ─────────────────────────────────────────────
  {
    name: 'fillet',
    context: 'part',
    description: 'Add a rounded fillet to selected edges. Always select edges first using selectEdgeByPoint or selectEdge before calling fillet — do not pass edgeNames. To fillet multiple edges, select the first edge with selectEdgeByPoint then add more using appendToSelection before calling fillet.',
    parameterDefs: [
      { key: 'radius', type: 'number', required: true },
    ],
  },
  {
    name: 'filletAllEdges',
    context: 'part',
    description: 'Apply a fillet of a given radius to all edges on the active part body.',
    parameterDefs: [
      { key: 'radius', type: 'number', required: true },
    ],
  },
  {
    name: 'chamfer',
    description: 'Add a chamfer bevel to selected edges. Always select edges first using selectEdgeByPoint or selectEdge before calling chamfer — do not pass edgeNames. To chamfer multiple edges, select the first edge with selectEdgeByPoint then add more using appendToSelection before calling chamfer.',
    context: 'part',
    parameterDefs: [
      { key: 'distance', type: 'number', required: true },
      { key: 'angle', type: 'number', required: true },
    ],
  },
  {
    name: 'shell',
    context: 'part',
    description: 'Hollow out a solid body with a specified wall thickness. To leave a face open, use getFaces to identify the face then pass openFaceName (feature name) and openFaceNormalX/Y/Z to specify which face to remove. Multiple open faces are not supported.',
    parameterDefs: [
      { key: 'thickness', type: 'number', required: true },
      { key: 'openFaceName', type: 'string', required: false },
      { key: 'openFaceNormalX', type: 'number', required: false },
      { key: 'openFaceNormalY', type: 'number', required: false },
      { key: 'openFaceNormalZ', type: 'number', required: false },
    ],
  },
  {
    name: 'draft',
    context: 'part',
    description: 'Apply a draft angle to faces. Always call getFaces first. Provide neutralFaceNormalX/Y/Z for the neutral face normal (e.g. top face normalZ=1 → neutralFaceNormalZ:1). Provide up to 6 side face normals as flat parameters: face1X/face1Y/face1Z, face2X/face2Y/face2Z, etc. angle: draft angle in degrees. Example for a box with top neutral and 4 side walls: draft({ angle:2, neutralFaceNormalZ:1, face1X:1, face1Y:0, face1Z:0, face2X:-1, face2Y:0, face2Z:0, face3X:0, face3Y:1, face3Z:0, face4X:0, face4Y:-1, face4Z:0 })',
    parameterDefs: [
      { key: 'angle', type: 'number', required: true },
      { key: 'neutralFaceNormalX', type: 'number', required: false },
      { key: 'neutralFaceNormalY', type: 'number', required: false },
      { key: 'neutralFaceNormalZ', type: 'number', required: false },
      { key: 'face1X', type: 'number', required: false },
      { key: 'face1Y', type: 'number', required: false },
      { key: 'face1Z', type: 'number', required: false },
      { key: 'face2X', type: 'number', required: false },
      { key: 'face2Y', type: 'number', required: false },
      { key: 'face2Z', type: 'number', required: false },
      { key: 'face3X', type: 'number', required: false },
      { key: 'face3Y', type: 'number', required: false },
      { key: 'face3Z', type: 'number', required: false },
      { key: 'face4X', type: 'number', required: false },
      { key: 'face4Y', type: 'number', required: false },
      { key: 'face4Z', type: 'number', required: false },
      { key: 'face5X', type: 'number', required: false },
      { key: 'face5Y', type: 'number', required: false },
      { key: 'face5Z', type: 'number', required: false },
      { key: 'face6X', type: 'number', required: false },
      { key: 'face6Y', type: 'number', required: false },
      { key: 'face6Z', type: 'number', required: false },
    ],
  },
  {
    name: 'dome',
    context: 'part',
    description: 'Create a dome on a face. Select the target face first.',
    parameterDefs: [
      { key: 'radius', type: 'number', required: true },
    ],
  },
  {
    name: 'filletVariable',
    context: 'part',
    description: 'Apply a fillet to a single edge with a radius that varies along its length. Select the edge first using selectEdgeByPoint or selectEdge before calling this command. radiusPoints: flat array of radius values along the edge from start to end.',
    parameterDefs: [
      { key: 'radiusPoints', type: 'array', itemType: 'number', required: true },
    ],
  },
  {
    name: 'filletFace',
    context: 'part',
    description: 'Apply a fillet between two faces. Specify faces by normal vector objects {x,y,z} for face1Normal and face2Normal, or by name strings for face1 and face2.',
    parameterDefs: [
      { key: 'face1Normal', type: 'object', required: false },
      { key: 'face2Normal', type: 'object', required: false },
      { key: 'face1', type: 'string', required: false },
      { key: 'face2', type: 'string', required: false },
      { key: 'radius', type: 'number', required: true },
    ],
  },
  {
    name: 'filletFullRound',
    context: 'part',
    description: 'Apply a full round fillet replacing a center face with a surface tangent to two side faces. Specify faces by normal vector objects {x,y,z} or by name strings.',
    parameterDefs: [
      { key: 'sideFace1Normal', type: 'object', required: false },
      { key: 'centerFaceNormal', type: 'object', required: false },
      { key: 'sideFace2Normal', type: 'object', required: false },
      { key: 'sideFace1', type: 'string', required: false },
      { key: 'centerFace', type: 'string', required: false },
      { key: 'sideFace2', type: 'string', required: false },
    ],
  },
  {
    name: 'shellMultiThickness',
    context: 'part',
    description: 'Hollow out a solid body with different wall thicknesses on specified faces. Use when wall thickness varies across faces.',
    parameterDefs: [
      { key: 'defaultThickness', type: 'number', required: true },
      { key: 'faceOverrides', type: 'array', itemType: 'object', required: true },
    ],
  },
  {
    name: 'wrap',
    context: 'part',
    description: 'Wrap flat sketch geometry onto a cylindrical or conical face. Specify the target face using faceNames (array of strings) OR faceCentroid ({x,y,z}) with faceNormal ({x,y,z}).',
    parameterDefs: [
      { key: 'sketchName', type: 'string', required: true },
      { key: 'faceNames', type: 'array', itemType: 'string', required: false },
      { key: 'faceCentroid', type: 'object', required: false },
      { key: 'faceNormal', type: 'object', required: false },
      { key: 'wrapType', type: 'string', required: false },
    ],
  },

  // ── Patterns  ──────────────────────────────────────────────────
  {
    name: 'linearPattern',
    context: 'part',
    description: 'Create a linear pattern of one or more features in one or two directions. Pass featureName for a single feature or featureNames array for multiple features to pattern together. For axis-aligned patterns pass direction1 as "X", "-X", "Y", "-Y", "Z", or "-Z" to control which direction the pattern goes. For arbitrary directions pass directionX1/directionY1/directionZ1 as a unit vector — the sign controls direction. count1: total number of instances including the original. spacing1: distance between instances in meters. For a second direction use direction2 or directionX2/directionY2/directionZ2 with count2 and spacing2. NOTE: skipping specific instances is not supported — if the user needs to omit specific instances from a hole pattern, do not use linearPattern; instead use holeWizardAtPoints with only the required hole positions listed explicitly.',    parameterDefs: [
      { key: 'featureName', type: 'string', required: false },
      { key: 'featureNames', type: 'array', itemType: 'string', required: false },
      { key: 'direction1', type: 'string', required: false },
      { key: 'directionX1', type: 'number', required: false },
      { key: 'directionY1', type: 'number', required: false },
      { key: 'directionZ1', type: 'number', required: false },
      { key: 'count1', type: 'number', required: true },
      { key: 'spacing1', type: 'number', required: true },
      { key: 'direction2', type: 'string', required: false },
      { key: 'directionX2', type: 'number', required: false },
      { key: 'directionY2', type: 'number', required: false },
      { key: 'directionZ2', type: 'number', required: false },
      { key: 'count2', type: 'number', required: false },
      { key: 'spacing2', type: 'number', required: false },
    ],
  },
  {
    name: 'circularPattern',
    context: 'part',
    description: 'Create a circular pattern of one or more features around an axis. Pass featureName for a single feature or featureNames array for multiple features to pattern together. axis: the rotation axis direction — use "X", "Y", or "Z" for world axes, or pass axisX/axisY/axisZ as a unit vector for an arbitrary axis. The axis is the direction the pattern rotates around (e.g. "Z" rotates instances around the Z axis like a clock face on the XY plane). count: total number of instances including the original. angle: total arc angle in degrees — use 360 for a full circle.',
    parameterDefs: [
      { key: 'featureName', type: 'string', required: false },
      { key: 'featureNames', type: 'array', itemType: 'string', required: false },
      { key: 'axis', type: 'string', required: false },
      { key: 'axisX', type: 'number', required: false },
      { key: 'axisY', type: 'number', required: false },
      { key: 'axisZ', type: 'number', required: false },
      { key: 'count', type: 'number', required: true },
      { key: 'angle', type: 'number', required: true },
    ],
  },
  {
    name: 'mirrorFeature',
    context: 'part',
    description: 'Mirror one or more features about a plane. Pass featureName for a single feature or featureNames array for multiple features to mirror together. mirrorPlane: use standard plane names "Front Plane", "Top Plane", "Right Plane", or any named reference plane.',
    parameterDefs: [
      { key: 'featureName', type: 'string', required: false },
      { key: 'featureNames', type: 'array', itemType: 'string', required: false },
      { key: 'mirrorPlane', type: 'string', required: true },
    ],
  },
  {
    name: 'curvePattern',
    context: 'part',
    description: 'Distribute one or more features at equal intervals along a sketch curve. curveName: the sketch name containing the curve (e.g. "Sketch2"). spacing: distance between instances in meters — if omitted, instances are equally spaced along the full curve length. The seed feature\'s offset from the curve is maintained for all instances.',
    parameterDefs: [
      { key: 'featureName', type: 'string', required: false },
      { key: 'featureNames', type: 'array', itemType: 'string', required: false },
      { key: 'curveName', type: 'string', required: true },
      { key: 'count', type: 'number', required: true },
      { key: 'spacing', type: 'number', required: false },
    ],
  },

  // ── Feature Tree ──────────────────────────────────────────────
  {
    name: 'getFeatureTree',
    context: 'part',
    description: 'Return all features in the feature tree with names, types, and suppression states.',
    parameterDefs: [],
  },
  {
    name: 'getFeatureByName',
    context: 'part',
    description: 'Return details about a specific feature by name.',
    parameterDefs: [
      { key: 'featureName', type: 'string', required: true },
    ],
  },
  {
    name: 'deleteFeature',
    context: 'part',
    description: 'Permanently delete a feature from the feature tree by name.',
    parameterDefs: [
      { key: 'featureName', type: 'string', required: true },
    ],
  },
  {
    name: 'suppressFeature',
    context: 'part',
    description: 'Suppress a feature so it is excluded from the model but not deleted.',
    parameterDefs: [
      { key: 'featureName', type: 'string', required: true },
    ],
  },
  {
    name: 'unsuppressFeature',
    context: 'part',
    description: 'Restore a suppressed feature back to the model.',
    parameterDefs: [
      { key: 'featureName', type: 'string', required: true },
    ],
  },
  {
    name: 'renameFeature',
    context: 'part',
    description: 'Rename a feature in the feature tree.',
    parameterDefs: [
      { key: 'oldName', type: 'string', required: true },
      { key: 'newName', type: 'string', required: true },
    ],
  },
  {
    name: 'reorderFeature',
    context: 'part',
    description: 'Move a feature to a different position in the feature tree. Provide moveAfter or moveBefore to specify the target position.',
    parameterDefs: [
      { key: 'featureName', type: 'string', required: true },
      { key: 'moveAfter', type: 'string', required: false },
      { key: 'moveBefore', type: 'string', required: false },
    ],
  },
  {
    name: 'rollbackTo',
    context: 'part',
    description: 'Roll the model back to a specific feature for inserting earlier features. Call rollbackToEnd when done.',
    parameterDefs: [
      { key: 'featureName', type: 'string', required: true },
    ],
  },
  {
    name: 'createFolder',
    context: 'part',
    description: 'Create an empty folder in the feature tree positioned before a specified feature. afterFeature: the feature the folder will appear before in the tree. Use groupFeaturesInFolder instead when you already know which features to put in the folder.',
    parameterDefs: [
      { key: 'folderName', type: 'string', required: true },
      { key: 'afterFeature', type: 'string', required: true },
    ],
  },
  {
    name: 'moveFeatureToFolder',
    context: 'part',
    description: 'Move a single feature into an existing folder in the feature tree. The folder must already exist — call createFolder or groupFeaturesInFolder first. Use groupFeaturesInFolder instead when moving multiple features at once.',
    parameterDefs: [
      { key: 'featureName', type: 'string', required: true },
      { key: 'folderName', type: 'string', required: true },
    ],
  },
  {
    name: 'groupFeaturesInFolder',
    context: 'part',
    description: 'Create a new folder containing one or more specified features in a single operation. This is the preferred way to organize features — use this instead of createFolder + moveFeatureToFolder when you know all the features upfront. featureNames: array of feature names to group together.',
    parameterDefs: [
      { key: 'featureNames', type: 'array', itemType: 'string', required: true },
      { key: 'folderName', type: 'string', required: true },
    ],
  },
  {
    name: 'removeFolder',
    context: 'part',
    description: 'Delete a folder from the feature tree. Features inside the folder are moved to the root of the tree — they are not deleted.',
    parameterDefs: [
      { key: 'folderName', type: 'string', required: true },
    ],
  },
  {
    name: 'getSolidBodies',
    context: 'part',
    description: 'Return a list of all solid bodies in the part.',
    parameterDefs: [],
  },
  {
    name: 'rollbackToEnd',
    context: 'part',
    description: 'Return the rollback bar to the end of the feature tree. Always call this after rollbackTo when done inserting or editing earlier features.',
    parameterDefs: [],
  },
  {
    name: 'editFeature',
    context: 'part',
    description: 'Open an existing feature for parameter editing by name. Use to change the depth, radius, or other parameters of an existing feature.',
    parameterDefs: [
      { key: 'featureName', type: 'string', required: true },
    ],
  },

  // ── Selection  ───────────────────────────────────────────
  {
    name: 'selectByName',
    context: ['part', 'assembly'],
    description: 'Select a single entity by its exact SolidWorks name and type. type: FACE, EDGE, VERTEX, SKETCH, PLANE, BODYFEATURE. Clears any existing selection first.',
    parameterDefs: [
      { key: 'name', type: 'string', required: true },
      { key: 'type', type: 'string', required: true },
      { key: 'append', type: 'boolean', required: false },
    ],
  },
  {
    name: 'selectFace',
    context: ['part', 'assembly'],
    description: 'Select a face on a named feature by face index. Use getFaces first to identify the correct face index. append: true adds to existing selection without clearing it.',
    parameterDefs: [
      { key: 'featureName', type: 'string', required: true },
      { key: 'faceIndex', type: 'number', required: false },
      { key: 'append', type: 'boolean', required: false },
    ],
  },
  {
    name: 'selectEdge',
    context: ['part', 'assembly'],
    description: 'Select an edge on a named feature by edge index. Use getEdges first to identify the correct edge index. append: true adds to existing selection without clearing it.',
    parameterDefs: [
      { key: 'featureName', type: 'string', required: true },
      { key: 'edgeIndex', type: 'number', required: false },
      { key: 'append', type: 'boolean', required: false },
    ],
  },
  {
    name: 'selectEdgeByPoint',
    context: ['part', 'assembly'],  
    description: 'Select the edge closest to a specified XYZ coordinate. The point must be on or very near the edge itself — do not use the face center. If the exact edge location is unknown, call getEdges first — it returns midX, midY, midZ for each edge which can be passed directly to selectEdgeByPoint. To select the top edge of a part, find the circle-type edge with the highest midZ in getEdges and use its midX, midY, midZ as coordinates. append: true adds to existing selection without clearing it — use to build up a multi-edge selection before calling fillet or chamfer.',    parameterDefs: [
      { key: 'x', type: 'number', required: true },
      { key: 'y', type: 'number', required: true },
      { key: 'z', type: 'number', required: true },
      { key: 'tolerance', type: 'number', required: false },
      { key: 'append', type: 'boolean', required: false },
    ],
  },
  {
    name: 'selectFaceByNormal',
    context: 'part',
    description: 'Select a single face by its normal direction. Use to select a face by orientation rather than by name. Optionally pass originX/Y/Z to disambiguate when multiple faces share the same normal. append: true adds to existing selection without clearing it.',
    parameterDefs: [
      { key: 'normalX', type: 'number', required: true },
      { key: 'normalY', type: 'number', required: true },
      { key: 'normalZ', type: 'number', required: true },
      { key: 'originX', type: 'number', required: false },
      { key: 'originY', type: 'number', required: false },
      { key: 'originZ', type: 'number', required: false },
      { key: 'append', type: 'boolean', required: false },
    ],
  },
  {
    name: 'selectFacesByNormal',
    context: 'part',
    description: 'Select all faces whose normals match a given direction within a tolerance. Use to select multiple coplanar or parallel faces at once, e.g. all vertical walls for draft.',
    parameterDefs: [
      { key: 'normalX', type: 'number', required: true },
      { key: 'normalY', type: 'number', required: true },
      { key: 'normalZ', type: 'number', required: true },
      { key: 'tolerance', type: 'number', required: false },
    ],
  },
  {
    name: 'selectVertexByPoint',
    context: ['part', 'assembly'],
    description: 'Select the vertex nearest to a specified XYZ coordinate. append: true adds to existing selection without clearing it.',
    parameterDefs: [
      { key: 'x', type: 'number', required: true },
      { key: 'y', type: 'number', required: true },
      { key: 'z', type: 'number', required: true },
      { key: 'tolerance', type: 'number', required: false },
      { key: 'append', type: 'boolean', required: false },
    ],
  },
  {
    name: 'selectComponentFace',
    context: 'assembly',
    description: 'Select a specific face on a named assembly component by face index. Use getComponentFaces first to identify the correct face index. append: true adds to existing selection without clearing it.',
    parameterDefs: [
      { key: 'componentName', type: 'string', required: true },
      { key: 'faceIndex', type: 'number', required: true },
      { key: 'append', type: 'boolean', required: false },
    ],
  },
  {
    name: 'selectAll',
    context: ['part', 'assembly', 'drawing'],
    description: 'Select all entities in the active document.',
    parameterDefs: [],
  },
  {
    name: 'clearSelection',
    context: ['part', 'assembly', 'drawing'],
    description: 'Clear all currently selected entities.',
    parameterDefs: [],
  },

  // ── Query  ───────────────────────────────────────────────
  {
    name: 'getFaces',
    context: 'part',
    description: 'Return all faces on the active part body. Returns face index, normal vector, area in m² and mm², centroid coordinates (cx/cy/cz), and derived flags: isHighestZ (face with highest centroid Z — physically the topmost face), isLowestZ (bottommost face), isLargest (face with greatest area). Always call getFaces before selecting a face — use areaMm2 to find the largest face, isHighestZ to find the topmost face, and centroid coordinates to reason about face position. Never assume which face is "top" or "largest" without checking getFaces output first. Curved faces (cylinders, fillets, etc.) return normalX/Y/Z of 0 — identify them by featureName, area, and centroid position instead.',
    parameterDefs: [
      { key: 'bodyIndex', type: 'number', required: false },
    ],
  },
  {
    name: 'getEdges',
    context: 'part',
    description: 'Return all edges on the active part body. Returns edge index, type (line/arc/circle), length, midpoint coordinates (midX, midY, midZ), and owning feature name for each edge. Use midX/midY/midZ directly as coordinates for selectEdgeByPoint to reliably select a specific edge. To find the top edge of a part, find the circle-type edge with the highest midZ value.',    parameterDefs: [
      { key: 'bodyIndex', type: 'number', required: false },
    ],
  },
  {
    name: 'getSelectedObjects',
    context: ['part', 'assembly', 'drawing'],
    description: 'Return a list of all currently selected entities including their names and types. Use to verify selection before applying a feature command.',
    parameterDefs: [],
  },
  {
    name: 'getComponentFaces',
    context: 'assembly',
    description: 'Return all faces on a specific assembly component by name. Returns face index, normal vector, area, and centroid for each face.',
    parameterDefs: [
      { key: 'componentName', type: 'string', required: true },
    ],
  },

  // ── Material & Properties ─────────────────────────────────────────────────
  {
    name: 'getMaterial',
    context: 'part',
    description: 'Return the material currently assigned to the active part.',
    parameterDefs: [],
  },
  {
    name: 'setMaterial',
    context: 'part',
    description: 'Assign a material from the SolidWorks library to the active part. For ANSI/US materials (aluminum alloys, AISI steels, etc.) use database: "SolidWorks Materials". For European DIN materials use database: "SolidWorks DIN Materials". Material names must match exactly — e.g. "6061 Alloy" not "6061 Aluminum Alloy", "Plain Carbon Steel" for generic steel. If setMaterial fails, call listMaterials with the correct database to find the exact name, then retry — do not substitute a different material without telling the user.',
    parameterDefs: [
      { key: 'materialName', type: 'string', required: true },
      { key: 'database', type: 'string', required: false },
    ],
  },
  {
    name: 'removeMaterial',
    context: 'part',
    description: 'Remove the assigned material from the active part.',
    parameterDefs: [],
  },
  {
    name: 'getMassProperties',
    context: ['part', 'assembly'],
    description: 'Return mass, volume, surface area, and center of mass.',
    parameterDefs: [],
  },
  {
    name: 'getCustomProperties',
    context: ['part', 'assembly', 'drawing'],
    description: 'Return all custom properties for the active document.',
    parameterDefs: [
      { key: 'configuration', type: 'string', required: false },
    ],
  },
  {
    name: 'setCustomProperty',
    context: ['part', 'assembly', 'drawing'],
    description: 'Set a custom property value such as part number or description.',
    parameterDefs: [
      { key: 'name', type: 'string', required: true },
      { key: 'value', type: 'string', required: true },
      { key: 'configuration', type: 'string', required: false },
    ],
  },
  {
    name: 'deleteCustomProperty',
    context: ['part', 'assembly', 'drawing'],
    description: 'Delete a custom property from the active document.',
    parameterDefs: [
      { key: 'name', type: 'string', required: true },
      { key: 'configuration', type: 'string', required: false },
    ],
  },
  {
    name: 'getMomentOfInertia',
    context: ['part', 'assembly'],
    description: 'Return the moment of inertia tensor for the active part or assembly. Use for structural or dynamic analysis.',
    parameterDefs: [
      { key: 'configuration', type: 'string', required: false },
    ],
  },
  {
    name: 'getMaterialProperties',
    context: 'part',
    description: 'Return physical properties of a named material (density, yield strength, elastic modulus) without assigning it. Use to evaluate a material before setting it.',
    parameterDefs: [
      { key: 'materialName', type: 'string', required: true },
      { key: 'database', type: 'string', required: false },
    ],
  },
  {
    name: 'listMaterials',
    context: 'part',
    description: 'Return available material names from a SolidWorks material database. Use database: "SolidWorks Materials" for ANSI/US materials including aluminum alloys and AISI steels. Use database: "SolidWorks DIN Materials" for European standard materials. Call this before setMaterial when the exact material name is uncertain.',
    parameterDefs: [
      { key: 'database', type: 'string', required: false },
      { key: 'filter', type: 'string', required: false },
    ],
  },

  // ── Measurement  ─────────────────────────────────────────
  {
    name: 'measureDistance',
    context: ['part', 'assembly'],
    description: 'Measure the minimum distance between two faces. Call getFaces first to identify face indices. faceIndex1 and faceIndex2: the indices of the two faces to measure between. Returns distance in meters and millimeters. For cylindrical wall thickness, identify the outer curved face (featureName from the base extrude/revolve, largest area, normalX/Y/Z all 0) and the inner curved face (featureName from Shell1, smaller area, normalX/Y/Z all 0) — measureDistance between those two indices returns the radial wall thickness. Curved faces return normalX/Y/Z of 0 — identify them by featureName and area.',
    parameterDefs: [
      { key: 'faceIndex1', type: 'number', required: true },
      { key: 'faceIndex2', type: 'number', required: true },
    ],
  },
  {
    name: 'measureAngle',
    context: ['part', 'assembly'],
    description: 'Measure the angle between two faces. entity1 and entity2 are objects with {cx,cy,cz} face centroid and {nx,ny,nz} face normal, or {name} for selection by name.',
    parameterDefs: [
      { key: 'entity1', type: 'object', required: true },
      { key: 'entity2', type: 'object', required: true },
    ],
  },
  {
    name: 'measureLength',
    context: ['part', 'assembly'],
    description: 'Measure the length of an edge. edgeNear is an object {x,y,z,tol} specifying a point near the edge.',
    parameterDefs: [
      { key: 'edgeNear', type: 'object', required: true },
    ],
  },
  {
    name: 'measureArea',
    context: ['part', 'assembly'],
    description: 'Measure the surface area of a face by name.',
    parameterDefs: [
      { key: 'entityName', type: 'string', required: true },
    ],
  },
  {
    name: 'measureRadius',
    context: ['part', 'assembly'],
    description: 'Measure the radius of a circular edge. Call getEdges first to find the edge index — look for edges with type "circle". edgeIndex: the index of the circular edge from getEdges output. Returns radius and diameter in both meters and millimeters.',
    parameterDefs: [
      { key: 'edgeIndex', type: 'number', required: true },
    ],
  },
  {
    name: 'measureBoundingBox',
    context: ['part', 'assembly'],
    description: 'Return the bounding box dimensions of the first solid body: sizeX, sizeY, sizeZ, and min/max extents.',
    parameterDefs: [],
  },
  {
    name: 'getSectionProperties',
    context: 'part',
    description: 'Return cross-section area, centroid, and moments of inertia for a named face.',
    parameterDefs: [
      { key: 'entityName', type: 'string', required: true },
    ],
  },
  {
    name: 'analyzeDraft',
    context: 'part',
    description: 'Approximate draft check: classifies faces by normal versus pull direction. Returns faces grouped as ok, insufficient, or negative relative to minAngle. Not a full SolidWorks draft analysis.',
    parameterDefs: [
      { key: 'pullDirX', type: 'number', required: true },
      { key: 'pullDirY', type: 'number', required: true },
      { key: 'pullDirZ', type: 'number', required: true },
      { key: 'minAngle', type: 'number', required: false },
    ],
  },
  {
    name: 'measureWallThickness',
    context: 'part',
    description: 'Return wall thickness values for flat-walled parts by finding antiparallel face pairs. Only reliable for parts with flat parallel walls (boxes, channels, ribs). Does NOT work for cylindrical or curved walls — for those, use getFaces to identify the outer and inner curved faces, then call measureDistance with their indices.',
    parameterDefs: [
      { key: 'faceNames', type: 'array', itemType: 'string', required: false },
      { key: 'minThickness', type: 'number', required: false },
    ],
  },
  {
    name: 'measureDiameter',
    context: ['part', 'assembly'],
    description: 'Measure the diameter of a circular edge. Call getEdges first to find the edge index — look for edges with type "circle". edgeIndex: the index of the circular edge from getEdges output. Returns diameter and radius in both meters and millimeters.',
    parameterDefs: [
      { key: 'edgeIndex', type: 'number', required: true },
    ],
  },
  {
    name: 'checkInterference',
    context: ['part', 'assembly'],
    description: 'Detect interference between two bodies or all bodies in the active part or assembly.',
    parameterDefs: [
      { key: 'body1', type: 'string', required: false },
      { key: 'body2', type: 'string', required: false },
    ],
  },
  {
    name: 'measureByPoints',
    context: ['part', 'assembly'],
    description: 'Return the distance between two XYZ coordinates. Use when coordinates are known but entity names are not.',
    parameterDefs: [
      { key: 'x1', type: 'number', required: true },
      { key: 'y1', type: 'number', required: true },
      { key: 'z1', type: 'number', required: true },
      { key: 'x2', type: 'number', required: true },
      { key: 'y2', type: 'number', required: true },
      { key: 'z2', type: 'number', required: true },
    ],
  },

  // ── Reference Geometry ────────────────────────────────────────────────────────

  {
    name: 'createOffsetPlane',
    context: 'part',
    description: 'Create a reference plane parallel to an existing plane or flat face at a specified offset distance. Use when you need a sketch plane that is not one of the three default planes. referencePlane: name of an existing plane ("Front Plane", "Top Plane", "Right Plane") or a feature face name from getFaces. offset: distance in meters — positive offsets in the normal direction of the reference plane, negative offsets in the opposite direction. Returns the name of the created plane for use in newSketch.',
    parameterDefs: [
      { key: 'referencePlane', type: 'string', required: true },
      { key: 'offset', type: 'number', required: true },
      { key: 'planeName', type: 'string', required: false },
    ],
  },
  {
    name: 'createAnglePlane',
    context: 'part',
    description: 'Create a reference plane at an angle to a flat face, rotated about one of that face\'s edges. Use for angled features or any sketch plane not parallel to a default plane. Call getFaces first to identify referenceFaceIndex and getEdges to identify referenceEdgeIndex — the edge must belong to the reference face. angle: rotation angle in degrees. Returns the name of the created plane for use in newSketch.',
    parameterDefs: [
      { key: 'referenceFaceIndex', type: 'number', required: true },
      { key: 'referenceEdgeIndex', type: 'number', required: true },
      { key: 'angle', type: 'number', required: true },
      { key: 'planeName', type: 'string', required: false },
    ],
  },
  {
    name: 'createMidplane',
    context: 'part',
    description: 'Create a reference plane exactly halfway between two parallel flat faces. Call getFaces first to identify the two face indices. faceIndex1 and faceIndex2 must be parallel faces — e.g. the front and back face of a box. Returns the name of the created plane for use in newSketch.',
    parameterDefs: [
      { key: 'faceIndex1', type: 'number', required: true },
      { key: 'faceIndex2', type: 'number', required: true },
      { key: 'planeName', type: 'string', required: false },
    ],
  },
  {
    name: 'createPlaneThrough3Points',
    context: 'part',
    description: 'Create a reference plane passing through three specified XYZ points or vertices. Use for inspection setups, machining fixtures, or any plane defined by three known locations in space. point1, point2, point3: each is an object with x, y, z coordinates in meters. Returns the name of the created plane.',
    parameterDefs: [
      { key: 'point1', type: 'object', required: true },
      { key: 'point2', type: 'object', required: true },
      { key: 'point3', type: 'object', required: true },
      { key: 'planeName', type: 'string', required: false },
    ],
  },
  {
    name: 'createPlaneOnSurface',
    context: 'part',
    description: 'Create a reference plane tangent to a curved surface (cylinder or sphere). Call getFaces first to identify the curved face — curved faces have normalX/Y/Z all 0. faceName: the featureName from getFaces. referencePlane: a plane that determines which side of the cylinder the tangent plane appears on — defaults to "Right Plane". Returns the name of the created plane for use in newSketch.',
    parameterDefs: [
      { key: 'faceName', type: 'string', required: true },
      { key: 'faceNormalX', type: 'number', required: false },
      { key: 'faceNormalY', type: 'number', required: false },
      { key: 'faceNormalZ', type: 'number', required: false },
      { key: 'referencePlane', type: 'string', required: false },
      { key: 'planeName', type: 'string', required: false },
    ],
  },
  {
    name: 'createRefAxis',
    context: 'part',
    description: 'Create a reference axis for use in circular patterns, revolve features, or measurements. type: "cylindricalFace" — axis through a cylindrical face (provide faceName, faceNormalX/Y/Z); "twoPlanes" — intersection of two planes (provide entity1, entity2); "twoPoints" — axis through two points (provide point1, point2 as {x,y,z}); "edge" — axis along a linear edge (provide edgeIndex from getEdges). Returns the name of the created axis.',
    parameterDefs: [
      { key: 'type', type: 'string', required: true },
      { key: 'faceName', type: 'string', required: false },
      { key: 'faceNormalX', type: 'number', required: false },
      { key: 'faceNormalY', type: 'number', required: false },
      { key: 'faceNormalZ', type: 'number', required: false },
      { key: 'entity1', type: 'string', required: false },
      { key: 'entity2', type: 'string', required: false },
      { key: 'edgeIndex', type: 'number', required: false },
      { key: 'point1', type: 'object', required: false },
      { key: 'point2', type: 'object', required: false },
      { key: 'axisName', type: 'string', required: false },
    ],
  },
  {
    name: 'createCoordinateSystem',
    context: 'part',
    description: 'Create a custom coordinate system at a vertex nearest to the specified origin point. Use for export alignment, simulation setups, or measurement reference frames. originX/Y/Z: the desired origin location in meters — the nearest model vertex will be used. The coordinate system axes default to world XYZ orientation. coordinateSystemName: optional name for the created coordinate system.',
    parameterDefs: [
      { key: 'originX', type: 'number', required: true },
      { key: 'originY', type: 'number', required: true },
      { key: 'originZ', type: 'number', required: true },
      { key: 'coordinateSystemName', type: 'string', required: false },
    ],
  },
  {
    name: 'listReferencePlanes',
    context: 'part',
    description: 'Return all reference planes in the feature tree including the three default planes (Front Plane, Top Plane, Right Plane) and any user-created reference planes. Use before calling newSketch to confirm available plane names. Returns plane names and types.',
    parameterDefs: [],
  },
  {
    name: 'listReferenceAxes',
    context: 'part',
    description: 'Return all reference axes in the feature tree including any user-created axes. Use before calling circularPattern or revolveBoss to confirm available axis names. Returns axis names and types.',
    parameterDefs: [],
  },
]




const contextDescription = (context) => {
  if (context === 'any') {
    return null
  }
  if (Array.isArray(context)) {
    return `Applies to: ${context.join(', ')}`
  }
  return `Applies to: ${context}`
}

const buildAllToolCommands = () => {
  return solidworksCommands.map(cmd => {
    const suffix = contextDescription(cmd.context)
    const description = suffix ? `${cmd.description} ${suffix}` : cmd.description
    return { name: cmd.name, description, parameterDefs: cmd.parameterDefs }
  })
}

const docTypeFromInt = (typeInt) => {
  if (typeInt === 1) return 'part'
  if (typeInt === 2) return 'assembly'
  if (typeInt === 3) return 'drawing'
  return null
}

export { solidworksCommands, buildAllToolCommands, docTypeFromInt }
