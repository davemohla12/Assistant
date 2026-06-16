using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swcommands;
using SolidWorks.Interop.swconst;

class RunnerRequest
{
    public string command { get; set; }
    public JsonElement? input { get; set; }
}

class Program
{
    [DllImport("oleaut32.dll")]
    private static extern int GetActiveObject(ref Guid rclsid, IntPtr pvReserved, [MarshalAs(UnmanagedType.IUnknown)] out object ppunk);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    private static ISldWorks swApp;
    private static ModelDoc2 explicitActiveDoc = null;

    private static async Task Connect()
    {
        swApp = null;
        while (swApp == null)
        {
            try
            {
                Type swType = Type.GetTypeFromProgID("SldWorks.Application");
                Guid clsid = swType.GUID;
                int hr = GetActiveObject(ref clsid, IntPtr.Zero, out object comObject);
                if (hr != 0) throw new Exception("GetActiveObject failed");
                var sw = (ISldWorks)comObject;
                var _ = sw.RevisionNumber();
                swApp = sw;
            }
            catch
            {
                await Task.Delay(1000);
            }
        }
    }

    // ─── Input helpers ───────────────────────────────────────────────────────

    private static JsonElement InputObj(RunnerRequest req)
    {
        if (req.input == null) return JsonDocument.Parse("{}").RootElement;
        var el = req.input.Value;
        if (el.ValueKind == JsonValueKind.Null || el.ValueKind == JsonValueKind.Undefined)
            return JsonDocument.Parse("{}").RootElement;
        return el;
    }

    private static string GetString(JsonElement root, string name, string defaultValue = "")
    {
        if (root.ValueKind != JsonValueKind.Object) return defaultValue;
        if (!root.TryGetProperty(name, out var p)) return defaultValue;
        if (p.ValueKind == JsonValueKind.String) return p.GetString() ?? defaultValue;
        return defaultValue;
    }

    private static bool GetBool(JsonElement root, string name, bool defaultValue = false)
    {
        if (root.ValueKind != JsonValueKind.Object) return defaultValue;
        if (!root.TryGetProperty(name, out var p)) return defaultValue;
        if (p.ValueKind == JsonValueKind.True) return true;
        if (p.ValueKind == JsonValueKind.False) return false;
        return defaultValue;
    }

    private static int GetInt(JsonElement root, string name, int defaultValue = 0)
    {
        if (root.ValueKind != JsonValueKind.Object) return defaultValue;
        if (!root.TryGetProperty(name, out var p)) return defaultValue;
        if (p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var i)) return i;
            return defaultValue;
        }

    private static double GetDouble(JsonElement root, string name, double defaultValue = 0)
        {
        if (root.ValueKind != JsonValueKind.Object) return defaultValue;
        if (!root.TryGetProperty(name, out var p)) return defaultValue;
        if (p.ValueKind == JsonValueKind.Number && p.TryGetDouble(out var d)) return d;
            return defaultValue;
        }

    private static string[] GetStringArray(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object) return new string[0];
        if (!root.TryGetProperty(name, out var p)) return new string[0];
        if (p.ValueKind != JsonValueKind.Array) return new string[0];
        var list = new List<string>();
        foreach (var item in p.EnumerateArray())
            if (item.ValueKind == JsonValueKind.String) list.Add(item.GetString());
        return list.ToArray();
    }

    // ─── SW helpers ──────────────────────────────────────────────────────────

    private static ModelDoc2 RequireActiveModel()
    {
        if (explicitActiveDoc != null)
        {
            try { var _ = explicitActiveDoc.GetTitle(); return explicitActiveDoc; }
            catch { explicitActiveDoc = null; }
        }
        var doc = (ModelDoc2)swApp.ActiveDoc;
        if (doc == null) throw new Exception("No active document");
        return doc;
    }

    private static PartDoc RequirePartDoc()
    {
        var doc = RequireActiveModel();
        if (doc.GetType() != (int)swDocumentTypes_e.swDocPART)
            throw new Exception("Active document must be a part file");
        return (PartDoc)doc;
    }

    private static SketchManager SketchMgr(ModelDoc2 doc) => (SketchManager)doc.SketchManager;

    private static void ExitSketchIfOpen(ModelDoc2 doc)
    {
        var sm = SketchMgr(doc);
        if (sm.ActiveSketch != null)
            sm.InsertSketch(true);
    }

    private static bool SelectById(ModelDoc2 doc, string name, string type, bool append, int mark = 0)
    {
        var ext = (ModelDocExtension)doc.Extension;
        return ext.SelectByID2(name, type, 0, 0, 0, append, mark, null, 0);
    }

    private static string GetLastSketchName(ModelDoc2 doc)
    {
        Feature lastSketch = null;
        Feature f = doc.GetType() == (int)swDocumentTypes_e.swDocPART
            ? (Feature)((PartDoc)doc).FirstFeature()
            : (Feature)doc.FirstFeature();
        while (f != null)
        {
            var typeName = f.GetTypeName2();
            if (typeName == "ProfileFeature" || 
                typeName == "3DProfileFeature" ||
                typeName.IndexOf("Sketch", StringComparison.OrdinalIgnoreCase) >= 0)
                lastSketch = f;
            f = (Feature)f.GetNextFeature();
        }
        return lastSketch?.Name;
    }

    private static bool SelectSketchByName(ModelDoc2 doc, string sketchName, int mark = 0)
    {
        var ext = (ModelDocExtension)doc.Extension;
        doc.ClearSelection2(true);
        return ext.SelectByID2(sketchName, "SKETCH", 0, 0, 0, false, mark, null, 0);
    }

    private static bool SelectSketchContourByRay(ModelDoc2 doc, string sketchName)
    {
        Feature lastSketch = null;
        Feature f = doc.GetType() == (int)swDocumentTypes_e.swDocPART
            ? (Feature)((PartDoc)doc).FirstFeature()
            : (Feature)doc.FirstFeature();
        while (f != null)
        {
            if (f.Name == sketchName) { lastSketch = f; break; }
            f = (Feature)f.GetNextFeature();
        }
        if (lastSketch == null) return false;
        var sk = lastSketch.GetSpecificFeature2() as Sketch;
        if (sk == null) return false;
        var xform = sk.ModelToSketchTransform as MathTransform;
        var xformData = xform?.ArrayData as double[];
        double nx = 0, ny = 0, nz = 1;
        if (xformData != null && xformData.Length >= 9)
        {
            nx = xformData[6]; ny = xformData[7]; nz = xformData[8];
        }
        double cx = 0, cy = 0, cz = 0;
        var pts = sk.GetSketchPoints2() as object[];
        if (pts != null && pts.Length > 0)
        {
            foreach (var p in pts)
            {
                var sp = p as SketchPoint;
                if (sp == null) continue;
                cx += sp.X; cy += sp.Y; cz += sp.Z;
            }
            cx /= pts.Length; cy /= pts.Length; cz /= pts.Length;
        }
        double offset = 0.001;
        double rx = cx - nx * offset;
        double ry = cy - ny * offset;
        double rz = cz - nz * offset;
        var ext = (ModelDocExtension)doc.Extension;
        var sm = (SelectionMgr)doc.SelectionManager;
        doc.ClearSelection2(true);
        sm.EnableContourSelection = true;
        var result = ext.SelectByRay(rx, ry, rz, nx, ny, nz, 0.001, 1, false, 0, 0);
        sm.EnableContourSelection = false;
        return result;
    }

    private static string ClassifyFeatureType(string rawType, string name)
    {
        var r = rawType.ToLowerInvariant();
        var n = (name ?? "").ToLowerInvariant();
        if (r.Contains("extrusion") || r.Contains("bossextrude") || r == "base-extrude" || r == "boss-extrude" || r.Contains("boss"))
        {
            if (r.Contains("cut") || n.Contains("cut")) return "cut";
            return "boss";
        }
        if (r == "ice")
        {
            return n.Contains("cut") ? "cut" : "boss";
        }
        if (r.Contains("cut") || n.Contains("cut")) return "cut";
        if (r.Contains("revolve"))
        {
            if (r.Contains("cut")) return "cut";
            return "revolve";
        }
        if (r.Contains("fillet")) return "fillet";
        if (r.Contains("chamfer")) return "chamfer";
        if (r.Contains("shell")) return "shell";
        if (r.Contains("rib")) return "rib";
        if (r.Contains("dome")) return "dome";
        if (r.Contains("pattern") || r.Contains("cpattern") || r.Contains("lpattern")) return "pattern";
        if (r.Contains("mirror")) return "mirror";
        if (r.Contains("hole") || r.Contains("wizard")) return "hole";
        if (r == "profilefeature") return "sketch";
        if (r.Contains("plane") || r.Contains("refplane")) return "plane";
        if (r.Contains("axis") || r.Contains("refaxis")) return "axis";
        if (r.Contains("folder")) return "folder";
        return rawType;
    }

    private static void SelectPointOnSelectedFace(ModelDoc2 doc)
    {
        var sm = (SelectionMgr)doc.SelectionManager;
        int n = sm.GetSelectedObjectCount2((int)swSelectOption_e.swSelectOptionDefault);
        Face2 face = null;
        for (int i = 1; i <= n; i++)
        {
            int t = sm.GetSelectedObjectType3(i, -1);
            if (t == (int)swSelectType_e.swSelFACES)
            {
                face = GetSelectedObjectSafe(sm, i) as Face2;
                break;
            }
        }
        if (face == null) return;
        var normal = face.Normal as double[];
        if (normal == null || normal.Length < 3) return;
        double nx = normal[0], ny = normal[1], nz = normal[2];
        var vEdges = face.GetEdges() as object[];
        if (vEdges == null || vEdges.Length == 0) return;
        double cx = 0, cy = 0, cz = 0;
        int ptCount = 0;
        foreach (var eo in vEdges)
        {
            var edge = eo as Edge;
            if (edge == null) continue;
            var sv = edge.GetStartVertex() as Vertex;
            var ev = edge.GetEndVertex() as Vertex;
            if (sv != null)
            {
                var p = sv.GetPoint() as double[];
                if (p != null && p.Length >= 3) { cx += p[0]; cy += p[1]; cz += p[2]; ptCount++; }
            }
            if (ev != null)
            {
                var p = ev.GetPoint() as double[];
                if (p != null && p.Length >= 3) { cx += p[0]; cy += p[1]; cz += p[2]; ptCount++; }
            }
        }
        if (ptCount == 0) return;
        cx /= ptCount; cy /= ptCount; cz /= ptCount;
        double offset = 0.0001;
        var ext = (ModelDocExtension)doc.Extension;
        ext.SelectByRay(
            cx + nx * offset, cy + ny * offset, cz + nz * offset,
            -nx, -ny, -nz,
            0.001,
            (int)swSelectType_e.swSelFACES,
            true,
            0, 0);
    }

    private static bool SelectSketchSegmentByName(ModelDoc2 doc, string segmentName)
    {
        var ext = (ModelDocExtension)doc.Extension;
        if (ext.SelectByID2(segmentName, "SKETCHSEGMENT", 0, 0, 0, true, 0, null, 0))
            return true;
        Feature lastSketch = null;
        Feature f = doc.GetType() == (int)swDocumentTypes_e.swDocPART
            ? (Feature)((PartDoc)doc).FirstFeature()
            : (Feature)doc.FirstFeature();
        while (f != null)
        {
            if (f.GetTypeName2() == "ProfileFeature")
                lastSketch = f;
            f = (Feature)f.GetNextFeature();
        }
        if (lastSketch != null)
        {
            var qualified = segmentName + "@" + lastSketch.Name;
            if (ext.SelectByID2(qualified, "SKETCHSEGMENT", 0, 0, 0, true, 0, null, 0))
                return true;
        }
        f = doc.GetType() == (int)swDocumentTypes_e.swDocPART
            ? (Feature)((PartDoc)doc).FirstFeature()
            : (Feature)doc.FirstFeature();
        while (f != null)
        {
            if (f.GetTypeName2() == "ProfileFeature")
            {
                var qualified = segmentName + "@" + f.Name;
                if (ext.SelectByID2(qualified, "SKETCHSEGMENT", 0, 0, 0, true, 0, null, 0))
                    return true;
            }
            f = (Feature)f.GetNextFeature();
        }
        return false;
    }

    private static double ResolveThreadDiameter(string size)
    {
        var s = size.Trim().ToUpperInvariant();
        var metricMap = new System.Collections.Generic.List<(string Key, double Val)>
        {
            ("M48",0.048),("M42",0.042),("M36",0.036),("M30",0.030),("M24",0.024),
            ("M20",0.020),("M16",0.016),("M14",0.014),("M12",0.012),("M10",0.010),
            ("M8",0.008),("M6",0.006),("M5",0.005),("M4",0.004),("M3",0.003),
            ("M2.5",0.0025),("M2",0.002),("M1.6",0.0016),("M1.2",0.0012),("M1",0.001)
        };
        foreach (var kv in metricMap)
        {
            if (s.StartsWith(kv.Key))
                return kv.Val;
        }
        return 0.006;
    }
    private static string ResolveThreadSizeString(string size)
    {
        var s = size.Trim().ToUpperInvariant();
        var metricPitch = new System.Collections.Generic.List<(string Key, string Val)>
        {
            ("M48","M48x5"),("M42","M42x4.5"),("M36","M36x4"),("M30","M30x3.5"),
            ("M24","M24x3"),("M20","M20x2.5"),("M16","M16x2"),("M14","M14x2"),
            ("M12","M12x1.75"),("M10","M10x1.5"),("M8","M8x1.25"),("M6","M6x1"),
            ("M5","M5x0.8"),("M4","M4x0.7"),("M3","M3x0.5"),("M2.5","M2.5x0.45"),
            ("M2","M2x0.4"),("M1.6","M1.6x0.35"),("M1.2","M1.2x0.25"),("M1","M1x0.25")
        };
        foreach (var kv in metricPitch)
        {
            if (s.StartsWith(kv.Key))
                return kv.Val;
        }
        return size;
    }
    private static int ResolveHoleFastenerType(int standard, string fastenerStyle, int holeType)
    {
        var style = (fastenerStyle ?? "").Trim().ToLowerInvariant();
        bool plainHoleDefault = string.IsNullOrEmpty(style) && holeType == (int)swWzdGeneralHoleTypes_e.swWzdCounterBore;
        if (standard == (int)swWzdHoleStandards_e.swStandardAnsiInch)
        {
            switch (style)
            {
                case "binding":               return 0;
                case "button":                return 1;
                case "fillister":             return 2;
                case "hexbolt":               return 3;
                case "hexcapscrew":           return 6;
                case "pan":                   return 8;
                case "socketheadcap":         return 9;
                case "socketshoulderscrew":   return 10;
                case "flathead":              return 14;
                case "ovalhead":              return 16;
                case "tapdrills":             return 23;
                case "tappedholebottoming":   return 26;
                case "tappedhole":            return 27;
                case "taperedpipetap":        return 25;
                case "screwclearances":       return 22;
                default:                      return plainHoleDefault ? 22 : 3;
            }
        }
        if (standard == (int)swWzdHoleStandards_e.swStandardAnsiMetric)
        {
            switch (style)
            {
                case "button":                return 28;
                case "hexbolt":               return 29;
                case "hexcapscrew":           return 30;
                case "pan":                   return 32;
                case "socketheadcap":         return 33;
                case "socketshoulderscrew":   return 34;
                case "flathead":              return 36;
                case "ovalhead":              return 37;
                case "tapdrills":             return 41;
                case "tappedholebottoming":   return 42;
                case "tappedhole":            return 43;
                case "screwclearances":       return 40;
                default:                      return plainHoleDefault ? 40 : 29;
            }
        }
        if (standard == (int)swWzdHoleStandards_e.swStandardDIN)
        {
            switch (style)
            {
                case "hexbolt":               return 63;
                case "hexcapscrew":           return 64;
                case "hexmachinescrew":       return 65;
                case "cheesehead":            return 62;
                case "pan":                   return 66;
                case "socketheadcap":         return 67;
                case "flathead":              return 69;
                case "ovalhead":              return 70;
                case "tapdrills":             return 74;
                case "tappedholebottoming":   return 75;
                case "tappedhole":            return 76;
                case "taperedpipetap":        return 77;
                case "screwclearances":       return 73;
                default:                      return plainHoleDefault ? 73 : 63;
            }
        }
        if (standard == (int)swWzdHoleStandards_e.swStandardJIS)
        {
            switch (style)
            {
                case "cheesehead":            return 149;
                case "fillister":             return 150;
                case "button":                return 151;
                case "hexbolt":               return 152;
                case "hexcapscrew":           return 153;
                case "hexmachinescrew":       return 154;
                case "pan":                   return 155;
                case "socketheadcap":         return 156;
                case "socketshoulderscrew":   return 157;
                case "flathead":              return 158;
                case "ovalhead":              return 159;
                case "tapdrills":             return 162;
                case "tappedholebottoming":   return 163;
                case "tappedhole":            return 164;
                case "taperedpipetap":        return 165;
                case "screwclearances":       return 161;
                default:                      return plainHoleDefault ? 161 : 152;
            }
        }
        switch (style)
        {
            case "cheesehead":            return 134;
            case "hexbolt":               return 135;
            case "hexcapscrew":           return 136;
            case "hexmachinescrew":       return 137;
            case "pan":                   return 138;
            case "socketheadcap":         return 139;
            case "flathead":              return 141;
            case "ovalhead":              return 142;
            case "tapdrills":             return 145;
            case "tappedholebottoming":   return 146;
            case "tappedhole":            return 147;
            case "taperedpipetap":        return 148;
            case "screwclearances":       return 144;
            default:                      return plainHoleDefault ? 144 : 135;
        }
    }
    private static double GetCounterboreDiameter(string size)
    {
        var lookup = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
        {
            { "M1.6", 0.0018 },
            { "M2",   0.0024 },
            { "M2.5", 0.0029 },
            { "M3",   0.0034 },
            { "M3.5", 0.0038 },
            { "M4",   0.0045 },
            { "M5",   0.0055 },
            { "M6",   0.0066 },
            { "M8",   0.009  },
            { "M10",  0.011  },
            { "M12",  0.0135 },
            { "M14",  0.0155 },
            { "M16",  0.0175 },
            { "M18",  0.019  },
            { "M20",  0.022  },
            { "M22",  0.024  },
            { "M24",  0.026  },
            { "M27",  0.030  },
            { "M30",  0.033  },
            { "M33",  0.036  },
            { "M36",  0.039  },
            { "M39",  0.043  },
            { "M42",  0.045  },
            { "M45",  0.048  },
            { "M48",  0.052  },
            { "M52",  0.056  },
            { "M56",  0.062  },
            { "M60",  0.066  },
            { "M64",  0.07   },
        };
        return lookup.TryGetValue(size, out var val) ? val : -1;
    }
    private static double GetCounterboreDepth(string size)
    {
        var lookup = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
        {
            { "M1.6", 0.0017 },
            { "M2",   0.002  },
            { "M2.5", 0.0025 },
            { "M3",   0.009  },
            { "M3.5", 0.0095 },
            { "M4",   0.01   },
            { "M5",   0.011  },
            { "M6",   0.013  },
            { "M8",   0.016  },
            { "M10",  0.02   },
            { "M12",  0.022  },
            { "M14",  0.025  },
            { "M16",  0.028  },
            { "M18",  0.032  },
            { "M20",  0.035  },
            { "M22",  0.038  },
            { "M24",  0.042  },
            { "M27",  0.048  },
            { "M30",  0.052  },
            { "M33",  0.058  },
            { "M36",  0.063  },
            { "M39",  0.07   },
            { "M42",  0.075  },
            { "M45",  0.08   },
            { "M48",  0.086  },
            { "M52",  0.092  },
            { "M56",  0.1    },
            { "M60",  0.106  },
            { "M64",  0.112  },
        };
        return lookup.TryGetValue(size, out var val) ? val : 0.068834;
    }
    private static Face2 SelectFaceForHole(ModelDoc2 doc, string featureName, double nx, double ny, double nz)
    {
        doc.ClearSelection2(true);
        var ext = (ModelDocExtension)doc.Extension;
        var part = doc as PartDoc;
        Face2 bestFace = null;
        double bestScore = -2;
        bool hasNormal = Math.Abs(nx) + Math.Abs(ny) + Math.Abs(nz) > 0.001;
        if (!string.IsNullOrWhiteSpace(featureName) && part != null)
        {
            object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
            if (vBodies is object[] bodies)
            {
                foreach (var bObj in bodies)
                {
                    if (!(bObj is Body2 body)) continue;
                    object vFaces = body.GetFaces();
                    if (!(vFaces is object[] faces)) continue;
                    foreach (var fObj in faces)
                    {
                        if (!(fObj is Face2 face)) continue;
                        var feat = face.GetFeature() as Feature;
                        if (feat == null || !string.Equals(feat.Name, featureName, StringComparison.OrdinalIgnoreCase)) continue;
                        double score;
                        if (hasNormal)
                        {
                            var n = face.Normal as double[];
                            if (n == null || n.Length < 3) continue;
                            score = n[0] * nx + n[1] * ny + n[2] * nz;
                        }
                        else
                        {
                            score = face.GetArea();
                        }
                        if (score > bestScore) { bestScore = score; bestFace = face; }
                    }
                }
            }
        }
        if (bestFace == null && part != null)
        {
            if (!hasNormal) return null;
            object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
            if (vBodies is object[] bodies)
            {
                foreach (var bObj in bodies)
                {
                    if (!(bObj is Body2 body)) continue;
                    object vFaces = body.GetFaces();
                    if (!(vFaces is object[] faces)) continue;
                    foreach (var fObj in faces)
                    {
                        if (!(fObj is Face2 face)) continue;
                        var n = face.Normal as double[];
                        if (n == null || n.Length < 3) continue;
                        double dot = n[0] * nx + n[1] * ny + n[2] * nz;
                        if (dot > bestScore) { bestScore = dot; bestFace = face; }
                    }
                }
            }
        }
        if (bestFace == null) return null;
        var nm = bestFace.Normal as double[];
        if (nm == null || nm.Length < 3) return null;
        var pt = FindFaceCentroid2(bestFace);
        double rayLen = 0.1;
        bool hit = ext.SelectByRay(
            pt[0] + nm[0] * rayLen, pt[1] + nm[1] * rayLen, pt[2] + nm[2] * rayLen,
            -nm[0], -nm[1], -nm[2],
            0.01, (int)swSelectType_e.swSelFACES, false, 0, 0);
        if (!hit)
        {
            var sd2 = (SelectionMgr)doc.SelectionManager;
            ((dynamic)bestFace).Select4(false, sd2.CreateSelectData());
        }
        var sm = (SelectionMgr)doc.SelectionManager;
        return sm.GetSelectedObjectCount2(0) > 0 ? sm.GetSelectedObject6(1, 0) as Face2 : null;
    }
    private static double[] FindFaceCentroid2(Face2 face)
    {
        object vEdges = face.GetEdges();
        double cx = 0, cy = 0, cz = 0;
        int count = 0;
        if (vEdges is object[] edges)
        {
            foreach (var eobj in edges)
            {
                if (!(eobj is Edge edge)) continue;
                var curve = edge.GetCurve() as Curve;
                if (curve == null) continue;
                double[] sp = edge.GetStartVertex() != null ? (double[])((Vertex)edge.GetStartVertex()).GetPoint() : null;
                double[] ep = edge.GetEndVertex() != null ? (double[])((Vertex)edge.GetEndVertex()).GetPoint() : null;
                if (sp != null) { cx += sp[0]; cy += sp[1]; cz += sp[2]; count++; }
                if (ep != null) { cx += ep[0]; cy += ep[1]; cz += ep[2]; count++; }
            }
        }
        if (count == 0)
        {
            double[] box = face.GetBox() as double[];
            if (box != null && box.Length >= 6)
                return new[] { (box[0] + box[3]) / 2, (box[1] + box[4]) / 2, (box[2] + box[5]) / 2 };
            return new[] { 0.0, 0.0, 0.0 };
        }
        return new[] { cx / count, cy / count, cz / count };
    }
    private static double[] FindFaceCentroid(Face2 face)
    {
        double[] box = face.GetBox() as double[];
        if (box != null && box.Length >= 6)
            return new double[] { (box[0] + box[3]) / 2, (box[1] + box[4]) / 2, (box[2] + box[5]) / 2 };
        object vEdges = face.GetEdges();
        double cx = 0, cy = 0, cz = 0;
        int count = 0;
        if (vEdges is object[] edges)
        {
            foreach (var eo in edges)
            {
                var edge = eo as Edge;
                if (edge == null) continue;
                var sv = edge.GetStartVertex() as Vertex;
                if (sv != null)
                {
                    double[] p = (double[])sv.GetPoint();
                    cx += p[0]; cy += p[1]; cz += p[2];
                    count++;
                }
            }
        }
        if (count > 0)
            return new double[] { cx / count, cy / count, cz / count };
        double[] n = (double[])face.Normal;
        return new double[] { n[0] * 0.01, n[1] * 0.01, n[2] * 0.01 };
    }

    private static void SelectSketchLineForAxis(ModelDoc2 doc, string axis, bool append, int mark)
    {
        if (string.IsNullOrWhiteSpace(axis)) return;
        var ext = (ModelDocExtension)doc.Extension;
        var upper = axis.Trim().ToUpperInvariant();
        double[] targetDir = upper == "X" ? new double[]{1,0,0}
                           : upper == "Y" ? new double[]{0,1,0}
                           : upper == "Z" ? new double[]{0,0,1}
                           : null;
        if (targetDir == null)
        {
            ext.SelectByID2(axis, "EXTSKETCHSEGMENT", 0, 0, 0, append, mark, null, 0);
            return;
        }
        Feature f = doc.GetType() == (int)swDocumentTypes_e.swDocPART
            ? (Feature)((PartDoc)doc).FirstFeature()
            : (Feature)doc.FirstFeature();
        while (f != null)
        {
            if (f.GetTypeName2() == "ProfileFeature")
            {
                var sk = f.GetSpecificFeature2() as Sketch;
                if (sk != null)
                {
                    object vSegs = sk.GetSketchSegments();
                    if (vSegs is object[] segs)
                    {
                        foreach (var so in segs)
                        {
                            var line = so as SketchLine;
                            if (line == null) continue;
                            var sp = line.GetStartPoint2() as SketchPoint;
                            var ep = line.GetEndPoint2() as SketchPoint;
                            if (sp == null || ep == null) continue;
                            double dx = ep.X - sp.X, dy = ep.Y - sp.Y, dz = ep.Z - sp.Z;
                            double len = Math.Sqrt(dx*dx + dy*dy + dz*dz);
                            if (len < 1e-9) continue;
                            double dot = Math.Abs(dx/len*targetDir[0] + dy/len*targetDir[1] + dz/len*targetDir[2]);
                            if (dot > 0.99)
                            {
                                var segName = ((SketchSegment)line).GetName() + "@" + f.Name;
                                if (ext.SelectByID2(segName, "EXTSKETCHSEGMENT", 0, 0, 0, append, mark, null, 0))
                                    return;
                            }
                        }
                    }
                }
            }
            f = (Feature)f.GetNextFeature();
        }
        string axisName = upper == "X" ? "X@Origin" : upper == "Y" ? "Y@Origin" : "Z@Origin";
        if (!ext.SelectByID2(axisName, "EXTSKETCHSEGMENT", 0, 0, 0, append, mark, null, 0))
            ext.SelectByRay(0, 0, 0, targetDir[0], targetDir[1], targetDir[2], 0.001,
                (int)swSelectType_e.swSelEDGES, append, mark, 0);
    }

    private static bool SelectFirstSegmentInSketch(ModelDoc2 doc, string sketchName, ModelDocExtension ext, int mark)
    {
        Feature f = doc.GetType() == (int)swDocumentTypes_e.swDocPART
            ? (Feature)((PartDoc)doc).FirstFeature()
            : (Feature)doc.FirstFeature();
        while (f != null)
        {
            if (f.Name == sketchName && f.GetTypeName2() == "ProfileFeature")
            {
                var sk = f.GetSpecificFeature2() as Sketch;
                if (sk != null)
                {
                    object vSegs = sk.GetSketchSegments();
                    if (vSegs is object[] segs && segs.Length > 0)
                    {
                        var seg = segs[0] as SketchSegment;
                        if (seg != null)
                        {
                            var segName = seg.GetName() + "@" + sketchName;
                            if (ext.SelectByID2(segName, "EXTSKETCHSEGMENT", 0, 0, 0, false, mark, null, 0))
                                return true;
                        }
                    }
                }
            }
            f = (Feature)f.GetNextFeature();
        }
        return false;
    }

    private static void SelectAxisForCircularPattern(ModelDoc2 doc, string axis, bool append)
    {
        if (string.IsNullOrWhiteSpace(axis)) return;
        var ext = (ModelDocExtension)doc.Extension;
        var upper = axis.Trim().ToUpperInvariant();
        string axisName = upper == "X" ? "X Axis" : upper == "Y" ? "Y Axis" : upper == "Z" ? "Z Axis" : axis;
        if (ext.SelectByID2(axisName, "AXIS", 0, 0, 0, append, 1, null, 0)) return;
        ext.SelectByID2(axis, "AXIS", 0, 0, 0, append, 1, null, 0);
    }

    private static bool SelectPatternDirectionWithResult(ModelDoc2 doc, string dir, bool append)
    {
        if (string.IsNullOrWhiteSpace(dir)) return false;
        int before = ((SelectionMgr)doc.SelectionManager).GetSelectedObjectCount2(-1);
        SelectPatternDirection(doc, dir, append);
        int after = ((SelectionMgr)doc.SelectionManager).GetSelectedObjectCount2(-1);
        return after > before;
    }

    private static void SelectPatternDirection(ModelDoc2 doc, string dir, bool append)
    {
        if (string.IsNullOrWhiteSpace(dir)) return;
        var ext = (ModelDocExtension)doc.Extension;
        var upper = dir.Trim().ToUpperInvariant();
        if (upper != "X" && upper != "Y" && upper != "Z")
        {
            ext.SelectByID2(dir, "EXTSKETCHSEGMENT", 0, 0, 0, append, 1, null, 0);
            return;
        }
        double[] targetDir = upper == "X" ? new double[]{1,0,0} : upper == "Y" ? new double[]{0,1,0} : new double[]{0,0,1};
        Feature f = doc.GetType() == (int)swDocumentTypes_e.swDocPART
            ? (Feature)((PartDoc)doc).FirstFeature()
            : (Feature)doc.FirstFeature();
        while (f != null)
        {
            if (f.GetTypeName2() == "ProfileFeature")
            {
                var sk = f.GetSpecificFeature2() as Sketch;
                if (sk != null)
                {
                    object vSegs = sk.GetSketchSegments();
                    if (vSegs is object[] segs)
                    {
                        foreach (var so in segs)
                        {
                            var line = so as SketchLine;
                            if (line == null) continue;
                            var sp = line.GetStartPoint2() as SketchPoint;
                            var ep = line.GetEndPoint2() as SketchPoint;
                            if (sp == null || ep == null) continue;
                            double dx = ep.X - sp.X, dy = ep.Y - sp.Y, dz = ep.Z - sp.Z;
                            double len = Math.Sqrt(dx*dx + dy*dy + dz*dz);
                            if (len < 1e-9) continue;
                            double dot = Math.Abs(dx/len*targetDir[0] + dy/len*targetDir[1] + dz/len*targetDir[2]);
                            if (dot > 0.99)
                            {
                                var segName = ((SketchSegment)line).GetName() + "@" + f.Name;
                                if (ext.SelectByID2(segName, "EXTSKETCHSEGMENT", 0, 0, 0, append, 1, null, 0))
                                    return;
                            }
                        }
                    }
                }
            }
            f = (Feature)f.GetNextFeature();
        }
    }

    private static double[] OffsetFromHole(double[] pt, double[] normal, double dist)
    {
        double ax = Math.Abs(normal[0]), ay = Math.Abs(normal[1]), az = Math.Abs(normal[2]);
        double ox, oy, oz;
        if (ax <= ay && ax <= az)
        {
            ox = dist; oy = 0; oz = 0;
        }
        else if (ay <= ax && ay <= az)
        {
            ox = 0; oy = dist; oz = 0;
        }
        else
        {
            ox = 0; oy = 0; oz = dist;
        }
        return new double[] { pt[0] + ox, pt[1] + oy, pt[2] + oz };
    }

    private static Feature FindFeatureByName(ModelDoc2 doc, string name)
    {
        Feature f;
        if (doc.GetType() == (int)swDocumentTypes_e.swDocPART)
            f = (Feature)((PartDoc)doc).FirstFeature();
        else
            f = (Feature)doc.FirstFeature();
        while (f != null)
        {
            if (string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) return f;
            f = (Feature)f.GetNextFeature();
        }
        return null;
    }

    private static bool IsReferenceAxisTypeName(string typeName2)
    {
        if (string.IsNullOrEmpty(typeName2)) return false;
        return string.Equals(typeName2, "RefAxis", StringComparison.OrdinalIgnoreCase);
    }

    private static HashSet<string> CollectRefAxisFeatureNames(ModelDoc2 doc)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Feature f = GetFirstFeature(doc);
        while (f != null)
        {
            if (IsReferenceAxisTypeName(f.GetTypeName2()))
                set.Add(f.Name);
            f = (Feature)f.GetNextFeature();
        }
        return set;
    }

    private static string ResolveReferenceAxisNameAfterInsert(ModelDoc2 doc, HashSet<string> namesBefore)
    {
        var selMgr = (SelectionMgr)doc.SelectionManager;
        if (selMgr.GetSelectedObjectCount2(-1) > 0)
        {
            var o = GetSelectedObjectSafe(selMgr, 1);
            if (o is Feature sf && IsReferenceAxisTypeName(sf.GetTypeName2()))
                return sf.Name;
        }
        Feature f = GetFirstFeature(doc);
        while (f != null)
        {
            if (IsReferenceAxisTypeName(f.GetTypeName2()) && !namesBefore.Contains(f.Name))
                return f.Name;
            f = (Feature)f.GetNextFeature();
        }
        return null;
    }

    private static Feature GetFirstFeature(ModelDoc2 doc)
    {
        if (doc == null) return null;
        if (doc.GetType() == (int)swDocumentTypes_e.swDocPART)
            return (Feature)((PartDoc)doc).FirstFeature();
        return (Feature)doc.FirstFeature();
    }

    private static bool SelectFaceByNormal(ModelDoc2 doc, double nx, double ny, double nz, bool append, int mark)
    {
        var part = doc as PartDoc;
        if (part == null) return false;
        object bodiesObj = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
        if (bodiesObj == null) return false;
        var bodies = bodiesObj as object[];
        if (bodies == null) return false;
        const double tol = 0.05;
        foreach (var bo in bodies)
        {
            var body = bo as Body2;
            if (body == null) continue;
            object facesObj = body.GetFaces();
            if (facesObj == null) continue;
            var faceArr = facesObj as object[];
            if (faceArr == null) continue;
            foreach (var fo in faceArr)
            {
                var face = fo as Face2;
                if (face == null) continue;
                double[] norm = face.Normal as double[];
                if (norm == null || norm.Length < 3) continue;
                if (Math.Abs(norm[0] - nx) < tol && Math.Abs(norm[1] - ny) < tol && Math.Abs(norm[2] - nz) < tol)
                {
                    double[] box = face.GetBox() as double[];
                    if (box == null || box.Length < 6) continue;
                    double cx = (box[0] + box[3]) / 2;
                    double cy = (box[1] + box[4]) / 2;
                    double cz = (box[2] + box[5]) / 2;
                    double offset = 0.01;
                    double ox = cx + nx * offset;
                    double oy = cy + ny * offset;
                    double oz = cz + nz * offset;
                    var ext2 = (ModelDocExtension)doc.Extension;
                    bool hit = ext2.SelectByRay(ox, oy, oz, -nx, -ny, -nz, 0.001,
                        (int)swSelectType_e.swSelFACES, append, mark, 0);
                    if (hit) return true;
                }
            }
        }
        return false;
    }

    private static double FindCircularEdgeRadius(ModelDoc2 doc, JsonElement input, string key)
    {
        if (!input.TryGetProperty(key, out var el) || el.ValueKind != JsonValueKind.Object) return 0;
        double px = el.TryGetProperty("x", out var ex) ? ex.GetDouble() : 0;
        double py = el.TryGetProperty("y", out var ey) ? ey.GetDouble() : 0;
        double pz = el.TryGetProperty("z", out var ez) ? ez.GetDouble() : 0;
        double tol = el.TryGetProperty("tol", out var et) ? et.GetDouble() : 0.02;
        var part = doc as PartDoc;
        if (part == null) return 0;
        object bodiesObj = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
        if (!(bodiesObj is object[] bodies)) return 0;
        double bestDist = double.MaxValue;
        double bestRadius = 0;
        foreach (var bo in bodies)
        {
            var body = bo as Body2;
            if (body == null) continue;
            object edgesObj2 = body.GetEdges();
            if (!(edgesObj2 is object[] edgeArr2)) continue;
            foreach (var eo in edgeArr2)
            {
                var edge = eo as Edge;
                if (edge == null) continue;
                var curve = edge.GetCurve() as Curve;
                if (curve == null) continue;
                double[] cp = curve.CircleParams as double[];
                if (cp == null || cp.Length < 7) continue;
                double cx = cp[0], cy = cp[1], cz = cp[2], r = cp[6];
                double d = Math.Sqrt((cx-px)*(cx-px) + (cy-py)*(cy-py) + (cz-pz)*(cz-pz));
                if (d < bestDist)
                {
                    bestDist = d;
                    bestRadius = r;
                }
            }
        }
        return bestDist <= tol ? bestRadius : 0;
    }

    private static void SelectFaceFromJsonEntity(ModelDoc2 doc, ModelDocExtension ext2, JsonElement input, string key, bool append)
    {
        if (!input.TryGetProperty(key, out var el) || el.ValueKind != JsonValueKind.Object) return;
        if (el.TryGetProperty("cx", out var ecx) && el.TryGetProperty("cy", out var ecy) && el.TryGetProperty("cz", out var ecz)
            && el.TryGetProperty("nx", out var enx) && el.TryGetProperty("ny", out var eny) && el.TryGetProperty("nz", out var enz))
        {
            double cx = ecx.GetDouble(), cy = ecy.GetDouble(), cz = ecz.GetDouble();
            double nx = enx.GetDouble(), ny = eny.GetDouble(), nz = enz.GetDouble();
            double ox = cx + nx * 0.01, oy = cy + ny * 0.01, oz = cz + nz * 0.01;
            ext2.SelectByRay(ox, oy, oz, -nx, -ny, -nz, 0.001,
                (int)swSelectType_e.swSelFACES, append, 0, 0);
        }
        else
        {
            var name = el.TryGetProperty("name", out var ne) ? ne.GetString() : null;
            if (!string.IsNullOrWhiteSpace(name))
                SelectById(doc, name, "FACE", append);
        }
    }

    private static void SelectEdgeNearPoint(ModelDoc2 doc, ModelDocExtension ext2, JsonElement input, string key, bool append)
    {
        if (!input.TryGetProperty(key, out var el) || el.ValueKind != JsonValueKind.Object) return;
        double px = el.TryGetProperty("x", out var ex) ? ex.GetDouble() : 0;
        double py = el.TryGetProperty("y", out var ey) ? ey.GetDouble() : 0;
        double pz = el.TryGetProperty("z", out var ez) ? ez.GetDouble() : 0;
        double tol = el.TryGetProperty("tol", out var et) ? et.GetDouble() : 0.01;
        bool circularOnly = el.TryGetProperty("circular", out var ec) && ec.GetBoolean();
        var part = doc as PartDoc;
        if (part == null) return;
        object bodiesObj = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
        if (!(bodiesObj is object[] bodies)) return;
        double bestDist = double.MaxValue;
        double[] bestPt = null;
        double[] bestNorm = null;
        bool bestIsCircular = false;
        double bestCircleRadius = 0;
        foreach (var bo in bodies)
        {
            var body = bo as Body2;
            if (body == null) continue;
            object facesObj = body.GetFaces();
            if (!(facesObj is object[] faceArr)) continue;
            foreach (var fo in faceArr)
            {
                var face = fo as Face2;
                if (face == null) continue;
                object edgesObj = face.GetEdges();
                if (!(edgesObj is object[] edgeArr)) continue;
                foreach (var eo in edgeArr)
                {
                    var edge = eo as Edge;
                    if (edge == null) continue;
                    double mx, my, mz;
                    var curveE = edge.GetCurve() as Curve;
                    if (curveE == null) continue;
                    bool isCirc = curveE.IsCircle();
                    if (circularOnly && !isCirc) continue;
                    if (isCirc)
                    {
                        double[] cPrm = curveE.CircleParams as double[];
                        if (cPrm == null || cPrm.Length < 3) continue;
                        mx = cPrm[0]; my = cPrm[1]; mz = cPrm[2];
                    }
                    else
                    {
                        var sv = edge.GetStartVertex() as Vertex;
                        var ev2 = edge.GetEndVertex() as Vertex;
                        if (sv != null && ev2 != null)
                        {
                            double[] sp = sv.GetPoint() as double[];
                            double[] ep = ev2.GetPoint() as double[];
                            if (sp == null || ep == null) continue;
                            mx = (sp[0] + ep[0]) / 2;
                            my = (sp[1] + ep[1]) / 2;
                            mz = (sp[2] + ep[2]) / 2;
                        }
                        else
                        {
                            curveE.GetEndParams(out double tStart, out double tEnd, out bool _, out bool __);
                            double tmid = (tStart + tEnd) / 2;
                            double[] cPt = curveE.Evaluate2(tmid, 0) as double[];
                            if (cPt == null || cPt.Length < 3) continue;
                            mx = cPt[0]; my = cPt[1]; mz = cPt[2];
                        }
                    }
                    double d = Math.Sqrt((mx-px)*(mx-px) + (my-py)*(my-py) + (mz-pz)*(mz-pz));
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestPt = new double[] { mx, my, mz };
                        double[] fn = face.Normal as double[];
                        bestNorm = fn;
                        bestIsCircular = isCirc;
                        if (isCirc)
                        {
                            double[] cPrmR = curveE.CircleParams as double[];
                            bestCircleRadius = cPrmR != null && cPrmR.Length >= 7 ? cPrmR[6] : 0;
                        }
                        else
                        {
                            bestCircleRadius = 0;
                        }
                    }
                }
            }
        }
        if (bestPt == null || bestDist > tol) return;
        double rnx = bestNorm != null ? bestNorm[0] : 0;
        double rny = bestNorm != null ? bestNorm[1] : 1;
        double rnz = bestNorm != null ? bestNorm[2] : 0;
        double rox, roy, roz;
        if (bestIsCircular && bestCircleRadius > 0)
        {
            double perpX = 1, perpY = 0, perpZ = 0;
            if (Math.Abs(rnx) > 0.9) { perpX = 0; perpY = 1; perpZ = 0; }
            rox = bestPt[0] + perpX * (bestCircleRadius + 0.005);
            roy = bestPt[1] + perpY * (bestCircleRadius + 0.005);
            roz = bestPt[2] + perpZ * (bestCircleRadius + 0.005);
        }
        else
        {
            rox = bestPt[0] + rnx * 0.005;
            roy = bestPt[1] + rny * 0.005;
            roz = bestPt[2] + rnz * 0.005;
        }
        ext2.SelectByRay(rox, roy, roz, -rnx, -rny, -rnz, 0.003,
            (int)swSelectType_e.swSelEDGES, append, 0, 0);
    }

    private static bool ReadNormalFromJson(JsonElement input, string key, out double nx, out double ny, out double nz)
    {
        nx = 0; ny = 0; nz = 0;
        if (!input.TryGetProperty(key, out var el) || el.ValueKind != JsonValueKind.Object) return false;
        nx = el.TryGetProperty("x", out var ex) ? ex.GetDouble() : 0;
        ny = el.TryGetProperty("y", out var ey) ? ey.GetDouble() : 0;
        nz = el.TryGetProperty("z", out var ez) ? ez.GetDouble() : 0;
        return true;
    }

    private static byte[] NormalizePersistReferenceData(object dataObj)
    {
        if (dataObj == null) return null;
        if (dataObj is byte[] bytes) return bytes;
        if (dataObj is object[] arr)
        {
            var outBytes = new List<byte>(arr.Length);
            for (var i = 0; i < arr.Length; i++)
            {
                var o = arr[i];
                if (o == null) continue;
                if (o is byte b)
                {
                    outBytes.Add(b);
                    continue;
                }
                try
                {
                    outBytes.Add(Convert.ToByte(o));
                }
                catch
                {
                }
            }
            return outBytes.Count > 0 ? outBytes.ToArray() : null;
        }
        return null;
    }

    private static string TryGetPersistReferenceBase64(ModelDoc2 doc, object selObj)
    {
        if (doc == null || selObj == null) return null;
        try
        {
            var ext = (ModelDocExtension)doc.Extension;
            var data = ext.GetPersistReference3(selObj);
            var raw = NormalizePersistReferenceData(data);
            if (raw == null || raw.Length == 0) return null;
            return Convert.ToBase64String(raw);
        }
        catch
        {
            return null;
        }
    }

    private static string FindFeatureNameOwningFaceByWalk(ModelDoc2 doc, Face2 targetFace)
    {
        if (doc == null || targetFace == null) return null;
        var targetPersist = TryGetPersistReferenceBase64(doc, targetFace);
        if (string.IsNullOrWhiteSpace(targetPersist)) return null;

        Feature f = GetFirstFeature(doc);
        while (f != null)
        {
            try
            {
                object facesObj = f.GetFaces();
                if (facesObj is object[] faces)
                {
                    for (var j = 0; j < faces.Length; j++)
                    {
                        if (faces[j] is Face2 ff)
                        {
                            var fp = TryGetPersistReferenceBase64(doc, ff);
                            if (fp != null && fp == targetPersist) return f.Name;
                        }
                    }
                }
            }
            catch
            {
            }
            f = (Feature)f.GetNextFeature();
        }
        return null;
    }

    private static string TryResolveOwningFeatureNameForFace(ModelDoc2 doc, Face2 face)
    {
        if (face == null) return null;
        try
        {
            var feat = face.GetFeature() as Feature;
            if (feat != null && !string.IsNullOrWhiteSpace(feat.Name)) return feat.Name;
        }
        catch
        {
        }
        return FindFeatureNameOwningFaceByWalk(doc, face);
    }

    private static object GetSelectedObjectSafe(SelectionMgr sm, int index)
    {
        if (sm == null) return null;
        try
        {
            var o = sm.GetSelectedObject6(index, -1);
            if (o != null) return o;
        }
        catch
        {
        }
        try
        {
            return sm.GetSelectedObject3(index);
        }
        catch
        {
            return null;
        }
    }

    private static object TryVertexGetEdges(object vtxObj)
    {
        if (vtxObj == null) return null;
        try
        {
            dynamic v = vtxObj;
            return v.GetEdges();
        }
        catch
        {
        }
        try
        {
            dynamic v = vtxObj;
            return v.IGetEdges();
        }
        catch
        {
        }
        return null;
    }

    private static string ResolveSelectedEntityDisplayName(ModelDoc2 doc, object selObj, int selType)
    {
        if (selObj == null) return null;
        try
        {
            if (selObj is Feature feat) return feat.Name;
            if (selObj is Body2 body) return body.Name;
            if (selObj is Face2 face2) return TryResolveOwningFeatureNameForFace(doc, face2);
            if (selObj is Edge edge)
            {
                try
                {
                    object twoFaces = edge.GetTwoAdjacentFaces2();
                    if (twoFaces is object[] faceArr && faceArr.Length > 0)
                    {
                        foreach (var fobj in faceArr)
                        {
                            var fn = fobj as Face2;
                            if (fn == null) continue;
                            var n = TryResolveOwningFeatureNameForFace(doc, fn);
                            if (!string.IsNullOrWhiteSpace(n)) return n;
                        }
                    }
                }
                catch { }
            }
            if (selObj is Vertex vtx)
            {
                var edgesObj = TryVertexGetEdges(vtx);
                if (edgesObj is object[] ea)
                {
                    for (var k = 0; k < ea.Length; k++)
                    {
                        if (!(ea[k] is Edge e0)) continue;
                        try
                        {
                            object twoFaces = e0.GetTwoAdjacentFaces2();
                            if (twoFaces is object[] faceArr2 && faceArr2.Length > 0)
                            {
                                var fn = faceArr2[0] as Face2;
                                if (fn != null)
                                {
                                    var n = TryResolveOwningFeatureNameForFace(doc, fn);
                                    if (!string.IsNullOrWhiteSpace(n)) return n;
                                }
                            }
                        }
                        catch { }
                    }
                }
            }
            if (selObj is Component2 comp)
            {
                try { return comp.Name2; } catch { return comp.Name; }
            }
        }
        catch { }
        return null;
    }

    private static int GuessDocTypeFromPath(string filePath)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        if (ext == ".sldprt") return (int)swDocumentTypes_e.swDocPART;
        if (ext == ".sldasm") return (int)swDocumentTypes_e.swDocASSEMBLY;
        if (ext == ".slddrw") return (int)swDocumentTypes_e.swDocDRAWING;
        throw new Exception("Cannot infer document type. Use .sldprt, .sldasm, or .slddrw");
    }

    private static int MapViewId(string viewName)
    {
        if (string.IsNullOrWhiteSpace(viewName)) return (int)swStandardViews_e.swIsometricView;
        var v = viewName.Trim().ToLowerInvariant();
        if (v.Contains("iso")) return (int)swStandardViews_e.swIsometricView;
        if (v.Contains("trimetric")) return (int)swStandardViews_e.swTrimetricView;
        if (v.Contains("dimetric")) return (int)swStandardViews_e.swDimetricView;
        if (v == "front") return (int)swStandardViews_e.swFrontView;
        if (v == "back") return (int)swStandardViews_e.swBackView;
        if (v == "top") return (int)swStandardViews_e.swTopView;
        if (v == "bottom") return (int)swStandardViews_e.swBottomView;
        if (v == "right") return (int)swStandardViews_e.swRightView;
        if (v == "left") return (int)swStandardViews_e.swLeftView;
            return (int)swStandardViews_e.swIsometricView;
        }

    private static double[] GetPointPair(JsonElement input, string x1, string y1, string x2, string y2)
    {
        return new[]
        {
            GetDouble(input, x1, 0), GetDouble(input, y1, 0), 0.0,
            GetDouble(input, x2, 0), GetDouble(input, y2, 0), 0.0
        };
    }

    // ─── Dispatch ────────────────────────────────────────────────────────────

    private static object Dispatch(string command, JsonElement input)
    {
        switch (command)
        {
            // ── Application & Document ────────────────────────────────────────

            case "getSolidWorksVersion":
                return new { revision = swApp.RevisionNumber(), dateCode = swApp.DateCode() };

            case "getActiveDocument":
                {
                    ModelDoc2 doc = null;
                    if (explicitActiveDoc != null)
                    {
                        try { var _ = explicitActiveDoc.GetTitle(); doc = explicitActiveDoc; }
                        catch { explicitActiveDoc = null; }
                    }
                    if (doc == null) doc = (ModelDoc2)swApp.ActiveDoc;
                    if (doc == null) return new { active = (object)null };
                    return new
                    {
                        active = new
                        {
                            title = doc.GetTitle(),
                            path = doc.GetPathName(),
                            type = doc.GetType(),
                            saveFlag = doc.GetSaveFlag()
                        }
                    };
                }

            case "getOpenDocuments":
                {
                    var list = new List<object>();
                    ModelDoc2 doc = (ModelDoc2)swApp.GetFirstDocument();
                    while (doc != null)
                    {
                        list.Add(new
                        {
                            title = doc.GetTitle(),
                            path = doc.GetPathName(),
                            type = doc.GetType(),
                            saveFlag = doc.GetSaveFlag()
                        });
                        doc = (ModelDoc2)doc.GetNext();
                    }
                    return new { documents = list };
                }

            case "newPart":
                explicitActiveDoc = null;
                swApp.NewPart();
                return new { started = true };

            case "newAssembly":
                explicitActiveDoc = null;
                swApp.NewAssembly();
                return new { started = true };

            case "insertComponent":
            {
                var doc = RequireActiveModel();
                if (doc.GetType() != (int)swDocumentTypes_e.swDocASSEMBLY)
                    throw new Exception("insertComponent requires an assembly document");
                var filePath2 = GetString(input, "filePath", "");
                if (string.IsNullOrWhiteSpace(filePath2)) throw new Exception("filePath is required");
                var x = GetDouble(input, "x", 0);
                var y = GetDouble(input, "y", 0);
                var z = GetDouble(input, "z", 0);
                var asm2 = (AssemblyDoc)doc;
                var comp = asm2.AddComponent4(filePath2, "", x, y, z);
                if (comp == null) throw new Exception($"insertComponent failed for '{filePath2}'");
                doc.ForceRebuild3(false);
                string compName;
                try { compName = comp.Name2; } catch { compName = comp.Name; }
                return new { componentName = compName, inserted = true };
            }

            case "newDrawing":
                {
                    var template = GetString(input, "templatePath", "");
                    if (string.IsNullOrWhiteSpace(template))
                        throw new Exception("templatePath is required for newDrawing");
                swApp.NewDocument(template, (int)swDwgPaperSizes_e.swDwgPaperA4size, 0.297, 0.21);
                    return new { started = true };
                }

            case "openDocument":
                {
                    explicitActiveDoc = null;
                    var filePath = GetString(input, "filePath", "");
                if (string.IsNullOrWhiteSpace(filePath)) throw new Exception("filePath is required");
                    var readOnly = GetBool(input, "readOnly", false);
                    var docType = GuessDocTypeFromPath(filePath);
                    int opts = (int)swOpenDocOptions_e.swOpenDocOptions_Silent;
                if (readOnly) opts |= (int)swOpenDocOptions_e.swOpenDocOptions_ReadOnly;
                int errs = 0, warns = 0;
                    var opened = (ModelDoc2)swApp.OpenDoc6(filePath, docType, opts, "", ref errs, ref warns);
                    return new { opened = opened != null, errors = errs, warnings = warns };
                }

            case "saveDocument":
            {
                var doc = RequireActiveModel();
                var path = doc.GetPathName();
                if (string.IsNullOrWhiteSpace(path))
                    throw new Exception("saveDocument: document has never been saved — use saveDocumentAs with a full file path first (e.g. C:\\Users\\davem\\Documents\\MyPart.sldprt)");
                int e = 0, w = 0;
                bool saved = doc.Save3((int)swSaveAsOptions_e.swSaveAsOptions_Silent, ref e, ref w);
                return new { saved, errors = e, warnings = w };
            }
            
            case "saveDocumentAs":
            {
                var doc = RequireActiveModel();
                var filePath = GetString(input, "filePath", "");
                if (string.IsNullOrWhiteSpace(filePath)) throw new Exception("filePath is required");

                // Resolve friendly location keywords
                var desktop = System.Environment.GetFolderPath(System.Environment.SpecialFolder.Desktop);
                var documents = System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments);
                var userProfile = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
                filePath = filePath
                    .Replace("%DESKTOP%", desktop, StringComparison.OrdinalIgnoreCase)
                    .Replace("%DOCUMENTS%", documents, StringComparison.OrdinalIgnoreCase)
                    .Replace("%USERPROFILE%", userProfile, StringComparison.OrdinalIgnoreCase);

                int saveErr = 0, saveWarn = 0;
                bool ok = doc.SaveAs4(filePath,
                    (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
                    (int)swSaveAsOptions_e.swSaveAsOptions_Silent,
                    ref saveErr, ref saveWarn);
                if (!ok) throw new Exception($"SaveAs failed (err={saveErr})");
                return new { saved = true, path = filePath };
            }
            case "closeDocument":
                {
                    var doc = RequireActiveModel();
                    explicitActiveDoc = null;
                if (GetBool(input, "saveFirst", false))
                    {
                    int e = 0, w = 0;
                        doc.Save3((int)swSaveAsOptions_e.swSaveAsOptions_Silent, ref e, ref w);
                    }
                    var name = doc.GetPathName();
                if (string.IsNullOrWhiteSpace(name)) name = doc.GetTitle();
                    swApp.CloseDoc(name);
                    return new { closed = true };
                }

            case "closeAllDocuments":
                {
                    explicitActiveDoc = null;
                    var ok = swApp.CloseAllDocuments(true);
                    return new { closedAll = ok };
                }

            case "activateDocument":
            {
                var titleOrPath = GetString(input, "titleOrPath", "");
                if (string.IsNullOrWhiteSpace(titleOrPath)) throw new Exception("titleOrPath is required");
                var targetFile = Path.GetFileName(titleOrPath).ToLowerInvariant();
                ModelDoc2 targetDoc = null;
                ModelDoc2 d = (ModelDoc2)swApp.GetFirstDocument();
                while (d != null)
                {
                    var docPath = d.GetPathName() ?? "";
                    var docTitle = d.GetTitle() ?? "";
                    if (docPath.Equals(titleOrPath, StringComparison.OrdinalIgnoreCase)
                        || Path.GetFileName(docPath).Equals(targetFile, StringComparison.OrdinalIgnoreCase)
                        || docTitle.Equals(titleOrPath, StringComparison.OrdinalIgnoreCase)
                        || (docTitle + Path.GetExtension(docPath)).Equals(targetFile, StringComparison.OrdinalIgnoreCase))
                    {
                        targetDoc = d;
                        break;
                    }
                    d = (ModelDoc2)d.GetNext();
                }
                if (targetDoc == null) throw new Exception("Document not open: " + titleOrPath);
                int errs = 0;
                var docFileName = Path.GetFileName(targetDoc.GetPathName());
                var namesToTry = new List<string> { docFileName, targetDoc.GetTitle(), targetDoc.GetTitle() + Path.GetExtension(docFileName) };
                foreach (var n in namesToTry)
                {
                    swApp.ActivateDoc3(n, true, (int)swRebuildOnActivation_e.swRebuildActiveDoc, ref errs);
                    errs = 0;
                }
                var mv = targetDoc.GetFirstModelView() as ModelView;
                mv?.Activate();
                explicitActiveDoc = targetDoc;
                return new { activated = targetDoc.GetTitle(), path = targetDoc.GetPathName(), errors = errs };
            }    

            case "exportFile":
            {
                var doc = RequireActiveModel();
                var filePath = GetString(input, "filePath", "");
                if (string.IsNullOrWhiteSpace(filePath)) throw new Exception("filePath is required");
                var fmt = GetString(input, "format", "").Trim().ToLowerInvariant();
                var fileExt = Path.GetExtension(filePath).ToLowerInvariant();
                if (System.IO.File.Exists(filePath))
                    System.IO.File.Delete(filePath);
                if (fileExt == ".stl" || fmt == "stl")
                {
                    swApp.SetUserPreferenceIntegerValue(
                        (int)swUserPreferenceIntegerValue_e.swSTLQuality,
                        (int)swSTLQuality_e.swSTLQuality_Fine);
                    swApp.SetUserPreferenceToggle(
                        (int)swUserPreferenceToggle_e.swSTLBinaryFormat, true);
                }
                int exportErrors = 0;
                int exportWarnings = 0;
                doc.Extension.SaveAs3(
                    filePath,
                    (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
                    (int)swSaveAsOptions_e.swSaveAsOptions_Silent,
                    null, null,
                    ref exportErrors, ref exportWarnings);
                if (!System.IO.File.Exists(filePath))
                {
                    var writtenPath = doc.GetPathName();
                    throw new Exception($"Export failed — SW wrote to '{writtenPath}' not '{filePath}' (errors={exportErrors})");
                }
                return new { saved = true, path = filePath, format = fmt.Length > 0 ? fmt : fileExt.TrimStart('.') };
            }

            // ── Document State ────────────────────────────────────────────────

            case "getDocumentInfo":
                {
                    var doc = RequireActiveModel();
                    return new
                    {
                        title = doc.GetTitle(),
                        path = doc.GetPathName(),
                        type = doc.GetType(),
                    saveFlag = doc.GetSaveFlag(),
                    modified = doc.GetSaveFlag()
                    };
                }

            case "rebuild":
                {
                    var doc = RequireActiveModel();
                    doc.FeatureManager.EditRollback((int)swMoveRollbackBarTo_e.swMoveRollbackBarToEnd, "");
                    var ok = doc.ForceRebuild3(false);
                    return new { rebuilt = ok };
                }

            case "undo":
                {
                    var doc = RequireActiveModel();
                    var steps = GetInt(input, "steps", 1);
                if (steps < 1) steps = 1;
                    doc.EditUndo2(steps);
                    return new { undone = steps };
                }

            case "redo":
                {
                    var doc = RequireActiveModel();
                    var steps = GetInt(input, "steps", 1);
                if (steps < 1) steps = 1;
                    doc.EditRedo2(steps);
                    return new { redone = steps };
                }

            case "clearSelection":
                {
                    var doc = RequireActiveModel();
                    doc.ClearSelection2(true);
                    return new { cleared = true };
                }

            case "getSelectionCount":
            case "getSelectedCount":
                {
                    var doc = RequireActiveModel();
                    var sm = (SelectionMgr)doc.SelectionManager;
                    var n = sm.GetSelectedObjectCount2((int)swSelectOption_e.swSelectOptionDefault);
                    return new { count = n };
                }

            case "getSelectedEntities":
            {
                var doc = RequireActiveModel();
                var sm = (SelectionMgr)doc.SelectionManager;
                var n = sm.GetSelectedObjectCount2((int)swSelectOption_e.swSelectOptionDefault);
                var items = new List<object>();
                for (var i = 1; i <= n; i++)
                {
                    var t = sm.GetSelectedObjectType3(i, -1);
                    var selObj = GetSelectedObjectSafe(sm, i);
                    var displayName = ResolveSelectedEntityDisplayName(doc, selObj, t);
                    var persistB64 = TryGetPersistReferenceBase64(doc, selObj);
                    items.Add(new
                    {
                        index = i,
                        type = t,
                        name = displayName,
                        persistentReferenceId = persistB64
                    });
                }
                return new { count = n, items };
            }

            // ── View & Display ────────────────────────────────────────────────

            case "setView":
            {
                var doc = RequireActiveModel();
                var viewName = GetString(input, "viewName", "isometric");
                var vid = MapViewId(viewName);
                doc.ShowNamedView2(viewName, vid);
                doc.ViewZoomtofit2();
                return new { view = viewName, viewId = vid };
            }

            case "zoomToFit":
            {
                var doc = RequireActiveModel();
                doc.ViewZoomtofit2();
                return new { zoomed = true };
            }

            case "zoomToSelection":
            {
                var doc = RequireActiveModel();
                doc.ViewZoomToSelection();
                return new { zoomed = true };
            }

                        case "setDisplayMode":
                {
                    var doc = RequireActiveModel();
                    var mode = GetString(input, "mode", "shaded").Trim().ToLowerInvariant();
                    if (mode.Contains("wire"))
                        doc.ViewDisplayWireframe();
                    else if (mode.Contains("grey") || mode.Contains("gray"))
                        doc.ViewDisplayHiddengreyed();
                    else if (mode.Contains("hidden"))
                        doc.ViewDisplayHiddenremoved();
                    else if (mode.Contains("edge"))
                    {
                        doc.ViewDisplayShaded();
                        doc.ViewOglShading();
                    }
                    else
                        doc.ViewDisplayShaded();
                return new { mode };
            }

            case "rotateTo":
            {
                var doc = RequireActiveModel();
                var mv = (ModelView)doc.ActiveView;
                if (mv == null) throw new Exception("No active view");
                var ax = GetDouble(input, "angleX", 0) * Math.PI / 180.0;
                var ay = GetDouble(input, "angleY", 0) * Math.PI / 180.0;
                var az = GetDouble(input, "angleZ", 0) * Math.PI / 180.0;
                var cx = Math.Cos(ax); var sx = Math.Sin(ax);
                var cy = Math.Cos(ay); var sy = Math.Sin(ay);
                var cz = Math.Cos(az); var sz = Math.Sin(az);
                var r00 = cy * cz; var r01 = cy * sz; var r02 = -sy;
                var r10 = sx * sy * cz - cx * sz; var r11 = sx * sy * sz + cx * cz; var r12 = sx * cy;
                var r20 = cx * sy * cz + sx * sz; var r21 = cx * sy * sz - sx * cz; var r22 = cx * cy;
                var mathUtil = (MathUtility)swApp.GetMathUtility();
                var data = new double[16];
                data[0] = r00; data[1] = r10; data[2] = r20;
                data[3] = r01; data[4] = r11; data[5] = r21;
                data[6] = r02; data[7] = r12; data[8] = r22;
                data[9] = 0; data[10] = 0; data[11] = 0;
                data[12] = 1; data[13] = 0; data[14] = 0; data[15] = 0;
                var mt = (MathTransform)mathUtil.CreateTransform(data);
                mv.Orientation3 = mt;
                mv.GraphicsRedraw(null);
                return new { rotatedTo = new { angleX = ax * 180 / Math.PI, angleY = ay * 180 / Math.PI, angleZ = az * 180 / Math.PI } };
            }

            case "getViewOrientation":
            {
                var doc = RequireActiveModel();
                var mv = (ModelView)doc.ActiveView;
                if (mv == null) return new { orientation = (object)null };
                return new { orientation = mv.Orientation3 };
            }

            case "setBackgroundColor":
            {
                // Background color is a system option — set via user preferences
                var doc = RequireActiveModel();
                var r = GetInt(input, "r", 255);
                var g = GetInt(input, "g", 255);
                var b = GetInt(input, "b", 255);
                // Encode as BGR int (SolidWorks color format)
                var colorRef = b * 65536 + g * 256 + r;
                swApp.SetUserPreferenceIntegerValue(
                    (int)swUserPreferenceIntegerValue_e.swSystemColorsViewportBackground, colorRef);
                doc.GraphicsRedraw2();
                return new { backgroundColorSet = true, r, g, b };
            }

            case "showSection":
            {
                var doc = RequireActiveModel();
                var plane = GetString(input, "plane", "Front Plane");
                var offset = GetDouble(input, "offset", 0);
                if (string.IsNullOrWhiteSpace(plane)) throw new Exception("plane is required");

                doc.ClearSelection2(true);
                var ext2sv = (ModelDocExtension)doc.Extension;
                bool selected = ext2sv.SelectByID2(plane, "PLANE", 0, 0, 0, false, 1, null, 0);
                if (!selected) throw new Exception($"showSection: could not select plane '{plane}'");

                var mvm = (ModelViewManager)doc.ModelViewManager;
                var sViewData = mvm.CreateSectionViewData();
                sViewData.FirstPlane = null;
                sViewData.FirstReverseDirection = false;
                sViewData.FirstOffset = offset;
                sViewData.FirstRotationX = 0;
                sViewData.FirstRotationY = 0;
                sViewData.ShowSectionCap = true;
                sViewData.KeepCapColor = false;
                sViewData.GraphicsOnlySection = false;
                sViewData.ZonalSection = true;
                sViewData.SectionedZones = 1;
                sViewData.SelectiveSection = true;
                sViewData.ExcludeSelectedItems = true;
                sViewData.TransparentSection = false;

                bool created = mvm.CreateSectionView(sViewData);
                if (!created) throw new Exception("showSection: CreateSectionView failed");

                doc.ClearSelection2(true);
                return new { sectionView = true, plane, offsetM = offset, offsetMm = offset * 1000 };
            }
            case "clearSection":
            {
                var doc = RequireActiveModel();
                // Toggle section view off by running the command again — SW treats it as a toggle
                swApp.RunCommand((int)swCommands_e.swCommands_SectionView, "");
                doc.GraphicsRedraw2();
                return new { sectionCleared = true };
            }

            case "saveNamedView":
            {
                var doc = RequireActiveModel();
                var viewName = GetString(input, "viewName", "");
                if (string.IsNullOrWhiteSpace(viewName)) throw new Exception("viewName is required");
                var mv = (ModelView)doc.ActiveView;
                if (mv == null) throw new Exception("No active view");
                doc.NameView(viewName);
                return new { saved = true, viewName };
            }

            // ── Sketch Management ─────────────────────────────────────────────

            case "newSketch":
            {
                var doc = RequireActiveModel();
                var plane = GetString(input, "plane", "");
                if (string.IsNullOrWhiteSpace(plane)) throw new Exception("plane is required");
                doc.ClearSelection2(true);
                var ext = (ModelDocExtension)doc.Extension;
                var sel = ext.SelectByID2(plane, "PLANE", 0, 0, 0, false, 0, null, 0);
                if (!sel) sel = ext.SelectByID2(plane, "FACE", 0, 0, 0, false, 0, null, 0);
                if (!sel) throw new Exception("Could not select plane or face: " + plane);
                SketchMgr(doc).InsertSketch(true);

                // Return sketch coordinate system so AI knows local axes in world space
                double sketchOriginX = 0, sketchOriginY = 0, sketchOriginZ = 0;
                double axisXx = 1, axisXy = 0, axisXz = 0;
                double axisYx = 0, axisYy = 1, axisYz = 0;

                try
                {
                    var activeSketch = SketchMgr(doc).ActiveSketch as Sketch;
                    if (activeSketch != null)
                    {
                        var xform = activeSketch.ModelToSketchTransform as MathTransform;
                        if (xform != null)
                        {
                            var mathUtil = (MathUtility)swApp.GetMathUtility();

                            // Transform world origin (0,0,0) to sketch coordinates to get sketch origin
                            var worldOrigin = (MathPoint)mathUtil.CreatePoint(new double[] { 0, 0, 0 });
                            var skOrigin = (MathPoint)worldOrigin.MultiplyTransform(xform);
                            double[] skOriginCoords = skOrigin.ArrayData as double[];
                            if (skOriginCoords != null && skOriginCoords.Length >= 3)
                            {
                                sketchOriginX = skOriginCoords[0];
                                sketchOriginY = skOriginCoords[1];
                                sketchOriginZ = skOriginCoords[2];
                            }

                            // Transform world X axis to get sketch X axis direction
                            var worldX = (MathVector)mathUtil.CreateVector(new double[] { 1, 0, 0 });
                            var skX = (MathVector)worldX.MultiplyTransform(xform);
                            double[] skXData = skX.ArrayData as double[];
                            if (skXData != null && skXData.Length >= 3)
                            {
                                axisXx = skXData[0]; axisXy = skXData[1]; axisXz = skXData[2];
                            }

                            // Transform world Y axis to get sketch Y axis direction
                            var worldY = (MathVector)mathUtil.CreateVector(new double[] { 0, 1, 0 });
                            var skY = (MathVector)worldY.MultiplyTransform(xform);
                            double[] skYData = skY.ArrayData as double[];
                            if (skYData != null && skYData.Length >= 3)
                            {
                                axisYx = skYData[0]; axisYy = skYData[1]; axisYz = skYData[2];
                            }
                        }
                    }
                }
                catch { }

                return new {
                    sketchStarted = true,
                    plane,
                    sketchOriginX, sketchOriginY, sketchOriginZ,
                    axisXx, axisXy, axisXz,
                    axisYx, axisYy, axisYz
                };
            }

            case "new3DSketch":
            {
                var doc = RequireActiveModel();
                SketchMgr(doc).Insert3DSketch(true);
                return new { sketch3DStarted = true };
            }

            case "newSketchOnSelectedFace":
            {
                var doc = RequireActiveModel();
                var selMgr = (SelectionMgr)doc.SelectionManager;
                int selCount = selMgr.GetSelectedObjectCount2((int)swSelectOption_e.swSelectOptionDefault);
                Face2 selectedFace = null;
                for (int i = 1; i <= selCount; i++)
                {
                    int t = selMgr.GetSelectedObjectType3(i, -1);
                    if (t == (int)swSelectType_e.swSelFACES)
                    {
                        selectedFace = GetSelectedObjectSafe(selMgr, i) as Face2;
                        break;
                    }
                }
                if (selectedFace == null) throw new Exception("No face is selected. Select a face before calling newSketchOnSelectedFace.");
                var sm = SketchMgr(doc);
                if (sm.ActiveSketch != null)
                {
                    var faceId = TryGetPersistReferenceBase64(doc, selectedFace);
                    sm.InsertSketch(true);
                    selectedFace = null;
                    if (faceId != null)
                    {
                        Feature feat = GetFirstFeature(doc);
                        while (feat != null && selectedFace == null)
                        {
                            try
                            {
                                object facesObj = feat.GetFaces();
                                if (facesObj is object[] faces)
                                {
                                    for (int j = 0; j < faces.Length && selectedFace == null; j++)
                                    {
                                        if (faces[j] is Face2 ff)
                                        {
                                            var fp = TryGetPersistReferenceBase64(doc, ff);
                                            if (fp != null && fp == faceId) selectedFace = ff;
                                        }
                                    }
                                }
                            }
                            catch { }
                            if (selectedFace == null) feat = (Feature)feat.GetNextFeature();
                        }
                    }
                    if (selectedFace == null) throw new Exception("No face is selected. The face reference was lost after exiting the sketch and could not be recovered.");
                }

                // Get face centroid in world coordinates before opening sketch
                double[] faceBox = selectedFace.GetBox() as double[];
                double wcx = faceBox != null && faceBox.Length >= 6 ? (faceBox[0] + faceBox[3]) / 2 : 0;
                double wcy = faceBox != null && faceBox.Length >= 6 ? (faceBox[1] + faceBox[4]) / 2 : 0;
                double wcz = faceBox != null && faceBox.Length >= 6 ? (faceBox[2] + faceBox[5]) / 2 : 0;

                // Get face normal = extrusion direction
                double extrudeDirX = 0, extrudeDirY = 0, extrudeDirZ = 0;
                double[] faceNormal = selectedFace.Normal as double[];
                if (faceNormal != null && faceNormal.Length >= 3)
                {
                    extrudeDirX = Math.Round(faceNormal[0], 6);
                    extrudeDirY = Math.Round(faceNormal[1], 6);
                    extrudeDirZ = Math.Round(faceNormal[2], 6);
                }

                doc.ClearSelection2(true);
                ((dynamic)selectedFace).Select4(false, selMgr.CreateSelectData());
                sm.InsertSketch(true);
                doc.ClearSelection2(true);

                // Transform face centroid and axes from world to sketch local coordinates
                double faceCentroidX = 0, faceCentroidY = 0;
                double axisXx = 1, axisXy = 0, axisXz = 0;
                double axisYx = 0, axisYy = 1, axisYz = 0;
                try
                {
                    var activeSketch = sm.ActiveSketch as Sketch;
                    if (activeSketch != null)
                    {
                        var sketchXform = activeSketch.ModelToSketchTransform as MathTransform;
                        if (sketchXform != null)
                        {
                            var mathUtil = (MathUtility)swApp.GetMathUtility();

                            // Transform face centroid to sketch local coordinates
                            var mathPt = (MathPoint)mathUtil.CreatePoint(new double[] { wcx, wcy, wcz });
                            var skPt = (MathPoint)mathPt.MultiplyTransform(sketchXform);
                            double[] skCoords = skPt.ArrayData as double[];
                            if (skCoords != null && skCoords.Length >= 2)
                            {
                                faceCentroidX = skCoords[0];
                                faceCentroidY = skCoords[1];
                            }

                            // Transform world X axis to get sketch X axis direction
                            var worldX = (MathVector)mathUtil.CreateVector(new double[] { 1, 0, 0 });
                            var skX = (MathVector)worldX.MultiplyTransform(sketchXform);
                            double[] skXData = skX.ArrayData as double[];
                            if (skXData != null && skXData.Length >= 3)
                            {
                                axisXx = skXData[0]; axisXy = skXData[1]; axisXz = skXData[2];
                            }

                            // Transform world Y axis to get sketch Y axis direction
                            var worldY = (MathVector)mathUtil.CreateVector(new double[] { 0, 1, 0 });
                            var skY = (MathVector)worldY.MultiplyTransform(sketchXform);
                            double[] skYData = skY.ArrayData as double[];
                            if (skYData != null && skYData.Length >= 3)
                            {
                                axisYx = skYData[0]; axisYy = skYData[1]; axisYz = skYData[2];
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    return new { sketchStarted = true, faceCentroidX = -999.0, faceCentroidY = -999.0, error = ex.Message };
                }

                return new {
                    sketchStarted = true,
                    faceCentroidX,
                    faceCentroidY,
                    extrudeDirX,
                    extrudeDirY,
                    extrudeDirZ,
                    axisXx, axisXy, axisXz,
                    axisYx, axisYy, axisYz
                };
            }

            case "exitSketch":
            {
                var doc = RequireActiveModel();
                var sm = SketchMgr(doc);
                var activeSketch = (Sketch)sm.ActiveSketch;
                string sketchName = null;
                if (activeSketch != null)
                {
                    Feature f = doc.GetType() == (int)swDocumentTypes_e.swDocPART
                        ? (Feature)((PartDoc)doc).FirstFeature()
                        : (Feature)doc.FirstFeature();
                    while (f != null)
                    {
                        if (f.GetTypeName2() == "ProfileFeature")
                        {
                            var skFeat = f.GetSpecificFeature2() as Sketch;
                            if (skFeat != null && skFeat == activeSketch) { sketchName = f.Name; break; }
                        }
                        f = (Feature)f.GetNextFeature();
                    }
                }
                sm.InsertSketch(true);
                return new { exited = true, sketchName };
            }

            case "getActiveSketch":
            {
                var doc = RequireActiveModel();
                var sm = SketchMgr(doc);
                var sk = (Sketch)sm.ActiveSketch;
                if (sk == null) return new { hasActiveSketch = false, active = (object)null, sketchName = (object)null };
                string skName = null;
                try
                {
                    Feature f = (Feature)((doc.GetType() == (int)swDocumentTypes_e.swDocPART)
                        ? ((PartDoc)doc).FirstFeature()
                        : doc.FirstFeature());
                    while (f != null)
                    {
                        if (f.GetTypeName2() == "ProfileFeature")
                        {
                            var skFeat = f.GetSpecificFeature2() as Sketch;
                            if (skFeat != null && skFeat == sk) { skName = f.Name; break; }
                        }
                        f = (Feature)f.GetNextFeature();
                    }
                }
                catch { }
                var resolvedName = skName ?? "active sketch";
                return new { hasActiveSketch = true, active = resolvedName, sketchName = resolvedName };
            }

            case "getSketchStatus":
            {
                var doc = RequireActiveModel();
                var sketchName = GetString(input, "sketchName", "");
                if (string.IsNullOrWhiteSpace(sketchName)) throw new Exception("sketchName is required");
                // Select and open the sketch to check status
                doc.ClearSelection2(true);
                if (!SelectById(doc, sketchName, "SKETCH", false))
                    throw new Exception("Sketch not found: " + sketchName);
                var feat = FindFeatureByName(doc, sketchName);
                if (feat == null) throw new Exception("Feature not found: " + sketchName);
                var sk = feat.GetSpecificFeature2() as Sketch;
                if (sk == null) throw new Exception("Not a sketch: " + sketchName);
                int status = sk.GetConstrainedStatus();
                string statusStr;
                if (status == (int)swConstrainedStatus_e.swFullyConstrained) statusStr = "fullyDefined";
                else if (status == (int)swConstrainedStatus_e.swOverConstrained) statusStr = "overDefined";
                else if (status == (int)swConstrainedStatus_e.swUnderConstrained) statusStr = "underDefined";
                else statusStr = "other";
                return new { sketchName, status = statusStr, rawStatus = status };
            }

            case "editSketch":
            {
                var doc = RequireActiveModel();
                var sketchName = GetString(input, "sketchName", "");
                if (string.IsNullOrWhiteSpace(sketchName)) throw new Exception("sketchName is required");
                doc.ClearSelection2(true);
                if (!SelectById(doc, sketchName, "SKETCH", false))
                    throw new Exception("Could not select sketch: " + sketchName);
                doc.EditSketch();
                return new { editingSketch = sketchName };
            }

            case "deleteSketch":
            {
                var doc = RequireActiveModel();
                var sketchName = GetString(input, "sketchName", "");
                if (string.IsNullOrWhiteSpace(sketchName)) throw new Exception("sketchName is required");
                doc.ClearSelection2(true);
                if (!SelectById(doc, sketchName, "SKETCH", false))
                    throw new Exception("Could not select sketch: " + sketchName);
                doc.Extension.DeleteSelection2((int)swDeleteSelectionOptions_e.swDelete_Absorbed);
                return new { deleted = sketchName };
            }

            case "listSketches":
            {
                var doc = RequireActiveModel();
                var list = new List<object>();
                Feature f = GetFirstFeature(doc);
                while (f != null)
                {
                    if (f.GetTypeName2() == "ProfileFeature")
                    {
                        var sk = f.GetSpecificFeature2() as Sketch;
                        if (sk != null)
                        {
                            int status = sk.GetConstrainedStatus();
                            string statusStr;
                            if (status == (int)swConstrainedStatus_e.swFullyConstrained) statusStr = "fullyDefined";
                            else if (status == (int)swConstrainedStatus_e.swOverConstrained) statusStr = "overDefined";
                            else if (status == (int)swConstrainedStatus_e.swUnderConstrained) statusStr = "underDefined";
                            else statusStr = "other";
                            list.Add(new
                            {
                                name = f.Name,
                                suppressed = f.IsSuppressed(),
                                status = statusStr
                            });
                        }
                    }
                    f = (Feature)f.GetNextFeature();
                }
                return new { sketches = list, count = list.Count };
            }

            // ── Sketch Geometry ───────────────────────────────────────────────

            case "drawLine":
            {
                var doc = RequireActiveModel();
                var p = GetPointPair(input, "x1", "y1", "x2", "y2");
                var seg = (SketchSegment)SketchMgr(doc).CreateLine(p[0], p[1], p[2], p[3], p[4], p[5]);
                string entityName = seg?.GetName() ?? "";
                return new { created = "line", entityName };
            }

            case "drawPolyline":
            {
                var doc = RequireActiveModel();
                if (!input.TryGetProperty("points", out var ptsEl) || ptsEl.ValueKind != JsonValueKind.Array)
                    throw new Exception("drawPolyline: points array is required");

                var coords = new List<double>();
                foreach (var p in ptsEl.EnumerateArray())
                    if (p.ValueKind == JsonValueKind.Number) coords.Add(p.GetDouble());

                if (coords.Count < 4 || coords.Count % 2 != 0)
                    throw new Exception("drawPolyline: points must be a flat array of [x1,y1, x2,y2, ...] with at least 2 points");

                bool closed = GetBool(input, "closed", false);
                var skMgr = SketchMgr(doc);
                var entityNames = new List<string>();

                for (int i = 0; i < coords.Count - 2; i += 2)
                {
                    var seg = (SketchSegment)skMgr.CreateLine(coords[i], coords[i+1], 0, coords[i+2], coords[i+3], 0);
                    if (seg != null) entityNames.Add(seg.GetName() ?? "");
                }

                if (closed && coords.Count >= 4)
                {
                    double lastX = coords[coords.Count - 2];
                    double lastY = coords[coords.Count - 1];
                    double firstX = coords[0];
                    double firstY = coords[1];
                    if (Math.Abs(lastX - firstX) > 1e-10 || Math.Abs(lastY - firstY) > 1e-10)
                    {
                        var seg = (SketchSegment)skMgr.CreateLine(lastX, lastY, 0, firstX, firstY, 0);
                        if (seg != null) entityNames.Add(seg.GetName() ?? "");
                    }
                }

                return new { created = "polyline", segments = entityNames.Count, closed, entityNames };
            }

            case "drawCenterLine":
            {
                var doc = RequireActiveModel();
                var p = GetPointPair(input, "x1", "y1", "x2", "y2");
                var seg = (SketchSegment)SketchMgr(doc).CreateCenterLine(p[0], p[1], p[2], p[3], p[4], p[5]);
                string entityName = seg?.GetName() ?? "";
                return new { created = "centerLine", entityName };
            }

            case "drawRectangle":
            {
                var doc = RequireActiveModel();
                var x1 = GetDouble(input, "x1", 0);
                var y1 = GetDouble(input, "y1", 0);
                var x2 = GetDouble(input, "x2", 0);
                var y2 = GetDouble(input, "y2", 0);
                var sm = SketchMgr(doc);
                var entityNames = new List<string>();
                SketchSegment seg;
                seg = (SketchSegment)sm.CreateLine(x1, y1, 0, x2, y1, 0); if (seg != null) entityNames.Add(seg.GetName() ?? "");
                seg = (SketchSegment)sm.CreateLine(x2, y1, 0, x2, y2, 0); if (seg != null) entityNames.Add(seg.GetName() ?? "");
                seg = (SketchSegment)sm.CreateLine(x2, y2, 0, x1, y2, 0); if (seg != null) entityNames.Add(seg.GetName() ?? "");
                seg = (SketchSegment)sm.CreateLine(x1, y2, 0, x1, y1, 0); if (seg != null) entityNames.Add(seg.GetName() ?? "");
                return new { created = "rectangle", entityNames };
            }

            case "drawCenterRectangle":
            {
                var doc = RequireActiveModel();
                var xc = GetDouble(input, "xc", 0);
                var yc = GetDouble(input, "yc", 0);
                var w = GetDouble(input, "width", 0);
                var h = GetDouble(input, "height", 0);
                var hx = w * 0.5; var hy = h * 0.5;
                var sm = SketchMgr(doc);
                var entityNames = new List<string>();
                SketchSegment seg;
                seg = (SketchSegment)sm.CreateLine(xc - hx, yc - hy, 0, xc + hx, yc - hy, 0); if (seg != null) entityNames.Add(seg.GetName() ?? "");
                seg = (SketchSegment)sm.CreateLine(xc + hx, yc - hy, 0, xc + hx, yc + hy, 0); if (seg != null) entityNames.Add(seg.GetName() ?? "");
                seg = (SketchSegment)sm.CreateLine(xc + hx, yc + hy, 0, xc - hx, yc + hy, 0); if (seg != null) entityNames.Add(seg.GetName() ?? "");
                seg = (SketchSegment)sm.CreateLine(xc - hx, yc + hy, 0, xc - hx, yc - hy, 0); if (seg != null) entityNames.Add(seg.GetName() ?? "");
                return new { created = "centerRectangle", entityNames };
            }

            case "drawCircle":
            {
                var doc = RequireActiveModel();
                var seg = (SketchSegment)SketchMgr(doc).CreateCircleByRadius(
                    GetDouble(input, "xc", 0), GetDouble(input, "yc", 0), 0,
                    GetDouble(input, "radius", 0));
                string entityName = seg?.GetName() ?? "";
                return new { created = "circle", entityName };
            }

            case "drawArc":
            {
                var doc = RequireActiveModel();
                var xc = GetDouble(input, "xc", 0); var yc = GetDouble(input, "yc", 0);
                var x1 = GetDouble(input, "x1", 0); var y1 = GetDouble(input, "y1", 0);
                var x2 = GetDouble(input, "x2", 0); var y2 = GetDouble(input, "y2", 0);
                var dir = (short)GetInt(input, "direction", 1);
                var seg = (SketchSegment)SketchMgr(doc).CreateArc(xc, yc, 0, x1, y1, 0, x2, y2, 0, dir);
                string entityName = seg?.GetName() ?? "";
                return new { created = "arc", entityName };
            }

            case "drawPolygon":
            {
                var doc = RequireActiveModel();
                var seg = (SketchSegment)SketchMgr(doc).CreatePolygon(
                    GetDouble(input, "xc", 0), GetDouble(input, "yc", 0), 0,
                    GetDouble(input, "radius", 0), 0, 0,
                    GetInt(input, "sides", 6),
                    GetBool(input, "inscribed", true));
                string entityName = seg?.GetName() ?? "";
                return new { created = "polygon", entityName };
            }

            case "drawSlot":
            {
                var doc = RequireActiveModel();
                var x1 = GetDouble(input, "x1", 0); var y1 = GetDouble(input, "y1", 0);
                var x2 = GetDouble(input, "x2", 0); var y2 = GetDouble(input, "y2", 0);
                var w = GetDouble(input, "width", 0);
                var r = w / 2.0;

                var sm = SketchMgr(doc);
                var slot = sm.CreateSketchSlot(
                    (int)swSketchSlotCreationType_e.swSketchSlotCreationType_line,
                    (int)swSketchSlotLengthType_e.swSketchSlotLengthType_CenterCenter,
                    r,      // width (radius)
                    x1, y1, 0,  // start point
                    x2, y2, 0,  // end point
                    0, 0, 0,    // unused for line type
                    1,          // construction: 0=construction, 1=normal
                    false       // add dimensions
                );

                if (slot == null) throw new Exception("drawSlot: failed to create slot");
                var seg = slot as SketchSegment;
                string entityName = seg?.GetName() ?? "";
                return new { created = "slot", entityName };
            }

            case "drawEllipse":
            {
                var doc = RequireActiveModel();
                var xc = GetDouble(input, "xc", 0); var yc = GetDouble(input, "yc", 0);
                var maj = GetDouble(input, "majorRadius", 0);
                var minr = GetDouble(input, "minorRadius", 0);
                var seg = (SketchSegment)SketchMgr(doc).CreateEllipse(xc, yc, 0, xc + maj, yc, 0, xc, yc + minr, 0);
                string entityName = seg?.GetName() ?? "";
                return new { created = "ellipse", entityName };
            }

            case "drawSpline":
            {
                var doc = RequireActiveModel();
                if (!input.TryGetProperty("points", out var pts) || pts.ValueKind != JsonValueKind.Array)
                    throw new Exception("points array is required");
                var coordList = new List<double>();
                foreach (var pt in pts.EnumerateArray())
                {
                    if (pt.ValueKind == JsonValueKind.Object)
                    {
                        coordList.Add(GetDouble(pt, "x", 0));
                        coordList.Add(GetDouble(pt, "y", 0));
                        coordList.Add(0.0);
                    }
                    else if (pt.ValueKind == JsonValueKind.Number)
                    {
                        coordList.Add(pt.GetDouble());
                    }
                }
                var coords = coordList.ToArray();
                var seg = (SketchSegment)SketchMgr(doc).CreateSpline2((object)coords, false);
                string entityName = seg?.GetName() ?? "";
                return new { created = "spline", pointCount = coordList.Count / 3, entityName };
            }

            case "drawPoint":
            {
                var doc = RequireActiveModel();
                SketchMgr(doc).CreatePoint(GetDouble(input, "x", 0), GetDouble(input, "y", 0), 0);
                return new { created = "point" };
            }

            // ── Sketch Tools ──────────────────────────────────────────────────

            case "trimEntity":
            {
                var doc = RequireActiveModel();
                SketchMgr(doc).SketchTrim(
                    (int)swSketchTrimChoice_e.swSketchTrimClosest,
                    GetDouble(input, "x", 0), GetDouble(input, "y", 0), 0);
                return new { trimmed = true };
            }

            case "extendEntity":
            {
                var doc = RequireActiveModel();
                SketchMgr(doc).SketchExtend(GetDouble(input, "x", 0), GetDouble(input, "y", 0), 0);
                return new { extended = true };
            }

            case "offsetEntities":
            {
                var doc = RequireActiveModel();
                var offset = GetDouble(input, "offset", 0);
                var both = GetBool(input, "bothDirections", false);
                SketchMgr(doc).SketchOffset(offset, both, true, false, false, false);
                return new { offset, bothDirections = both };
            }

            case "convertEntities":
            {
                // Selected edges/faces must already be selected before calling
                var doc = RequireActiveModel();
                SketchMgr(doc).SketchUseEdge3(false, false);
                return new { converted = true };
            }

            case "intersectEntities":
            {
                var doc = RequireActiveModel();
                var entityNames = GetStringArray(input, "entityNames");
                if (entityNames.Length == 0) throw new Exception("entityNames array is required");
                doc.ClearSelection2(true);
                foreach (var en in entityNames)
                {
                    // Try face first, then body, then feature
                    if (!SelectById(doc, en, "FACE", true))
                        if (!SelectById(doc, en, "SOLIDBODY", true))
                            SelectById(doc, en, "BODYFEATURE", true);
                }
                // SketchIntersectEntities projects the intersection of selected
                // 3D geometry with the current sketch plane
                SketchMgr(doc).SketchUseEdge3(true, false);
                return new { intersected = true, entities = entityNames };
            }

            case "mirrorEntities":
            {
                var doc = RequireActiveModel();
                var mirrorLine = GetString(input, "mirrorLine", "");
                if (!string.IsNullOrWhiteSpace(mirrorLine))
                {
                    // Select mirror line with append=true to add it without clearing sketch entities
                    SelectById(doc, mirrorLine, "SKETCHSEGMENT", true);
                }
                doc.SketchMirror();
                return new { mirrored = true };
            }

            case "addRelation":
            {
                // Build the relation string expected by AddRelation
                // Format: "entity1Name entity2Name ... relationType"
                var doc = RequireActiveModel();
                var entityNames = GetStringArray(input, "entityNames");
                var relationType = GetString(input, "relationType", "");
                if (entityNames.Length == 0) throw new Exception("entityNames array is required");
                if (string.IsNullOrWhiteSpace(relationType)) throw new Exception("relationType is required");
                // Select all entities
                doc.ClearSelection2(true);
                foreach (var en in entityNames)
                    SelectById(doc, en, "SKETCHSEGMENT", true);
                // Map relation type string to SW relation type string
                doc.SketchAddConstraints(MapRelationType(relationType));
                return new { relationAdded = relationType, entities = entityNames };
            }

            case "addDimension":
            {
                var doc = RequireActiveModel();
                var entityName = GetString(input, "entityName", "");
                var value = GetDouble(input, "value", 0);
                var x = GetDouble(input, "x", 0);
                var y = GetDouble(input, "y", 0);
                // Select entity first
                if (!string.IsNullOrWhiteSpace(entityName))
                {
                    doc.ClearSelection2(true);
                    SelectById(doc, entityName, "SKETCHSEGMENT", false);
                }
                var dd = (DisplayDimension)doc.AddDimension2(x, y, 0);
                if (dd != null && value != 0)
                {
                    var dim = (Dimension)dd.GetDimension();
                    if (dim != null)
                        dim.SetSystemValue3(value,
                            (int)swSetValueInConfiguration_e.swSetValue_InThisConfiguration, null);
                }
                return new { dimensionAdded = true, value };
            }

            case "fullyDefineSketch":
            {
                var doc = RequireActiveModel();
                var sm = SketchMgr(doc);
                var relMask =
                    (int)swSketchFullyDefineRelationType_e.swSketchFullyDefineRelationType_Equal |
                    (int)swSketchFullyDefineRelationType_e.swSketchFullyDefineRelationType_Horizontal |
                    (int)swSketchFullyDefineRelationType_e.swSketchFullyDefineRelationType_Vertical;
                sm.FullyDefineSketch(true, true, relMask, true, 0, null, 0, null, 0, 0);
                return new { fullyDefined = true };
            }

            case "deleteSketchEntity":
            {
                var doc = RequireActiveModel();
                var entityName = GetString(input, "entityName", "");
                if (string.IsNullOrWhiteSpace(entityName)) throw new Exception("entityName is required");
                doc.ClearSelection2(true);
                bool selected = doc.Extension.SelectByID2(entityName, "SKETCHSEGMENT", 0, 0, 0, false, 0, null, 0);
                if (!selected)
                    selected = doc.Extension.SelectByID2(entityName, "SKETCHPOINT", 0, 0, 0, false, 0, null, 0);
                if (!selected)
                    throw new Exception($"deleteSketchEntity: could not find entity '{entityName}'");
                doc.EditDelete();
                return new { deleted = entityName };
            }

            case "moveEntities":
            {
                var doc = RequireActiveModel();
                var entityNames = GetStringArray(input, "entityNames");
                if (entityNames.Length == 0) throw new Exception("entityNames array is required");
                var dx = GetDouble(input, "dx", 0);
                var dy = GetDouble(input, "dy", 0);
                doc.ClearSelection2(true);
                foreach (var en in entityNames)
                    SelectById(doc, en, "SKETCHSEGMENT", true);
                // MoveOrCopy(NumX, Dx, NumY, Dy, KeepRelations, Copy, NumCopies)
                swApp.RunCommand(852, "");
                return new { moved = true, entityNames, dx, dy, note = "MoveOrCopy command launched — call captureScreenshot to verify the result" };            
            }

            case "scaleEntities":
            {
                var doc = RequireActiveModel();
                var entityNames = GetStringArray(input, "entityNames");
                if (entityNames.Length == 0) throw new Exception("entityNames array is required");
                var scaleFactor = GetDouble(input, "scaleFactor", 1.0);
                var xc = GetDouble(input, "xc", 0);
                var yc = GetDouble(input, "yc", 0);
                doc.ClearSelection2(true);
                foreach (var en in entityNames)
                    SelectById(doc, en, "SKETCHSEGMENT", true);
                // Scale(Xc, Yc, Zc, ScaleFactor, Copy, NumCopies)
               swApp.RunCommand(853, "");
               return new { scaled = true, entityNames, scaleFactor, xc, yc, note = "Scale command launched — call captureScreenshot to verify the result" };
            }

            case "rotateEntities":
            {
                var doc = RequireActiveModel();
                var entityNames = GetStringArray(input, "entityNames");
                if (entityNames.Length == 0) throw new Exception("entityNames array is required");
                var angleDeg = GetDouble(input, "angle", 0);
                var angleRad = angleDeg * Math.PI / 180.0;
                var xc = GetDouble(input, "xc", 0);
                var yc = GetDouble(input, "yc", 0);
                doc.ClearSelection2(true);
                foreach (var en in entityNames)
                    SelectById(doc, en, "SKETCHSEGMENT", true);
                // Rotate(Xc, Yc, Zc, Angle, Copy, NumCopies)
                swApp.RunCommand(854, "");
                return new { rotated = true, entityNames, angleDeg, xc, yc, note = "RotateOrCopy command launched — call captureScreenshot to verify the result" };           
            }

         // ── Extrude ───────────────────────────────────────────────────────

            case "extrudeBoss":
            {
                var doc = RequireActiveModel();
                var depth = GetDouble(input, "depth", 0.01);
                var midPlane = GetBool(input, "midPlane", false);
                var direction = GetBool(input, "direction", false);
                var fm = (FeatureManager)doc.FeatureManager;

                EnsureSketchSelected(doc);

                int endCondition = midPlane
                    ? (int)swEndConditions_e.swEndCondMidPlane
                    : (int)swEndConditions_e.swEndCondBlind;

                var feat = fm.FeatureExtrusion2(
                    true,
                    direction,
                    false,
                    endCondition,
                    (int)swEndConditions_e.swEndCondBlind,
                    depth,
                    0.00254,
                    false, false, false, false,
                    1.74532925199433E-02, 1.74532925199433E-02,
                    false, false, false, false,
                    true,
                    true,
                    true,
                    (int)swEndConditions_e.swEndCondBlind,
                    0,
                    false
                );

                ((SelectionMgr)doc.SelectionManager).EnableContourSelection = false;
                if (feat == null) throw new Exception("Extrude boss failed — check that a closed sketch profile is active");
                doc.ClearSelection2(true);

                // Get bounding box of the resulting solid body
                double minX = 0, minY = 0, minZ = 0, maxX = 0, maxY = 0, maxZ = 0;
                try
                {
                    var part = doc as PartDoc;
                    if (part != null)
                    {
                        object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
                        if (vBodies is object[] bodies && bodies.Length > 0)
                        {
                            var body = (Body2)bodies[0];
                            double[] box = body.GetBodyBox() as double[];
                            if (box != null && box.Length >= 6)
                            {
                                minX = Math.Round(box[0], 6);
                                minY = Math.Round(box[1], 6);
                                minZ = Math.Round(box[2], 6);
                                maxX = Math.Round(box[3], 6);
                                maxY = Math.Round(box[4], 6);
                                maxZ = Math.Round(box[5], 6);
                            }
                        }
                    }
                }
                catch { }

                return new {
                    created = feat.Name,
                    type = "extrudeBoss",
                    depth,
                    midPlane,
                    minX, minY, minZ,
                    maxX, maxY, maxZ
                };
            }

            case "extrudeCut":
            {
                var doc = RequireActiveModel();
                var throughAll = GetBool(input, "throughAll", false);
                var depth = GetDouble(input, "depth", 0.01);
                var flip = GetBool(input, "direction", false);
                var endCond = throughAll
                    ? (int)swEndConditions_e.swEndCondThroughAll
                    : (int)swEndConditions_e.swEndCondBlind;
                var sketchToSelect = GetString(input, "sketchName", "");
                if (string.IsNullOrWhiteSpace(sketchToSelect))
                    sketchToSelect = GetLastSketchName(doc);
                if (!string.IsNullOrWhiteSpace(sketchToSelect))
                    SelectSketchByName(doc, sketchToSelect);
                var fm = (FeatureManager)doc.FeatureManager;
                var feat = fm.FeatureCut4(
                    true,    // Sd
                    flip,    // Flip
                    false,   // Dir
                    endCond, // T1
                    (int)swEndConditions_e.swEndCondBlind,   // T2
                    depth,   // D1
                    0.00254, // D2
                    false, false, false, false,
                    1.74532925199433E-02, 1.74532925199433E-02,
                    false, false, false, false,
                    false,  // NormalCut
                    true,   // UseFeatScope
                    true,   // UseAutoSelect
                    true,   // AssemblyFeatureScope
                    true,   // AutoSelectComponents
                    false,  // PropagateFeatureToParts
                    (int)swEndConditions_e.swEndCondBlind, // T0
                    0,      // StartOffset
                    false,  // FlipStartOffset
                    false   // OptimizeGeometry
                );
                ((SelectionMgr)doc.SelectionManager).EnableContourSelection = false;
                if (feat == null)
                {
                    doc.ForceRebuild3(false);
                    throw new Exception("Extrude cut failed — check that a closed sketch profile is active");
                }
                doc.ClearSelection2(true);
                return new { created = feat.Name, type = "extrudeCut", throughAll, depth };
            }

            case "extrudeBossBothDirections":
            {
                var doc = RequireActiveModel();
                var depth1 = GetDouble(input, "depth1", 0.01);
                var depth2 = GetDouble(input, "depth2", 0.01);
                var fm = (FeatureManager)doc.FeatureManager;

                EnsureSketchSelected(doc);

                var feat = fm.FeatureExtrusion3(
                    false,  // Sd: NOT single direction (both)
                    false, false,
                    (int)swEndConditions_e.swEndCondBlind,
                    (int)swEndConditions_e.swEndCondBlind,
                    depth1, depth2,
                    false, false, false, false,
                    0, 0,
                    false, false, false, false,
                    true, false, true,
                    (int)swEndConditions_e.swEndCondBlind,
                    0, false
                );
                if (feat == null) throw new Exception("Extrude boss both directions failed");
                doc.ClearSelection2(true);
                return new { created = feat.Name, type = "extrudeBossBothDirections", depth1, depth2 };
            }

            case "extrudeBossThroughAll":
            {
                var doc = RequireActiveModel();
                var fm = (FeatureManager)doc.FeatureManager;

                EnsureSketchSelected(doc);

                var feat = fm.FeatureExtrusion3(
                    true, false, false,
                    (int)swEndConditions_e.swEndCondThroughAll,
                    (int)swEndConditions_e.swEndCondBlind,
                    0.01, 0,
                    false, false, false, false,
                    0, 0,
                    false, false, false, false,
                    true, false, true,
                    (int)swEndConditions_e.swEndCondBlind,
                    0, false
                );
                if (feat == null) throw new Exception("Extrude boss through all failed");
                return new { created = feat.Name, type = "extrudeBossThroughAll" };
            }

            case "extrudeBossThinWall":
            {
                var doc = RequireActiveModel();
                var depth = GetDouble(input, "depth", 0.01);
                var thickness = GetDouble(input, "thickness", 0.002);
                var flip = GetBool(input, "direction", false);
                var fm = (FeatureManager)doc.FeatureManager;

                EnsureSketchSelected(doc);

                var feat = fm.FeatureExtrusionThin2(
                    true,   // Sd: single direction
                    flip,   // Flip
                    false,  // Dir
                    (int)swEndConditions_e.swEndCondBlind,
                    (int)swEndConditions_e.swEndCondBlind,
                    depth, 0.00254,
                    false, false, false, false,
                    1.74532925199433E-02, 1.74532925199433E-02,
                    false, false, false, false,
                    true,
                    thickness, thickness, thickness,
                    0,
                    0,
                    false,
                    0.005,
                    true, true,
                    0, 0, false
                );
                if (feat == null) throw new Exception("Extrude boss thin wall failed — check that an open sketch profile is active");
                doc.ClearSelection2(true);
                return new { created = feat.Name, type = "extrudeBossThinWall", depth, thickness };
            }

            case "extrudeBossToSurface":
            {
                var doc = RequireActiveModel();
                var fm = (FeatureManager)doc.FeatureManager;
                var extDoc = (ModelDocExtension)doc.Extension;

                var sketchName = GetLastSketchName(doc);
                if (string.IsNullOrWhiteSpace(sketchName))
                    throw new Exception("extrudeBossToSurface: no sketch found — create and exit a sketch first");

                var surfaceName = GetString(input, "surfaceName", "");
                var normalX = GetDouble(input, "faceNormalX", 0);
                var normalY = GetDouble(input, "faceNormalY", 0);
                var normalZ = GetDouble(input, "faceNormalZ", 1);
                var flip = GetBool(input, "direction", false);

                if (string.IsNullOrWhiteSpace(surfaceName))
                    throw new Exception("extrudeBossToSurface requires surfaceName — call getFaces first to identify the target face");

                // Find target face
                Face2 targetFace = null;
                var partDoc = (PartDoc)doc;
                var bodies = partDoc.GetBodies2((int)swBodyType_e.swSolidBody, false) as object[];
                if (bodies != null)
                {
                    foreach (var b in bodies)
                    {
                        var body = b as Body2;
                        if (body == null) continue;
                        var faces = body.GetFaces() as object[];
                        if (faces == null) continue;
                        foreach (var f in faces)
                        {
                            var face = f as Face2;
                            if (face == null) continue;
                            var feat = face.GetFeature() as Feature;
                            if (feat == null || !string.Equals(feat.Name, surfaceName, StringComparison.OrdinalIgnoreCase)) continue;
                            double[] normal = face.Normal as double[];
                            if (normal == null || normal.Length < 3) continue;
                            if (Math.Abs(normal[0] - normalX) < 0.01 &&
                                Math.Abs(normal[1] - normalY) < 0.01 &&
                                Math.Abs(normal[2] - normalZ) < 0.01)
                            {
                                targetFace = face;
                                break;
                            }
                        }
                        if (targetFace != null) break;
                    }
                }

                if (targetFace == null)
                    throw new Exception($"extrudeBossToSurface: could not find face on feature '{surfaceName}' with the specified normal — call getFaces to verify");

                // Get face centroid
                double[] box = targetFace.GetBox() as double[];
                double[] faceNormal = targetFace.Normal as double[];
                double fpx = (box[0] + box[3]) / 2;
                double fpy = (box[1] + box[4]) / 2;
                double fpz = (box[2] + box[5]) / 2;

                // Set view to face the target face directly
                if (Math.Abs(faceNormal[0]) > 0.9)
                {
                    if (faceNormal[0] > 0)
                        doc.ShowNamedView2("*Right", (int)swStandardViews_e.swRightView);
                    else
                        doc.ShowNamedView2("*Left", (int)swStandardViews_e.swLeftView);
                }
                else if (Math.Abs(faceNormal[1]) > 0.9)
                {
                    if (faceNormal[1] > 0)
                        doc.ShowNamedView2("*Top", (int)swStandardViews_e.swTopView);
                    else
                        doc.ShowNamedView2("*Bottom", (int)swStandardViews_e.swBottomView);
                }
                else
                {
                    if (faceNormal[2] > 0)
                        doc.ShowNamedView2("*Front", (int)swStandardViews_e.swFrontView);
                    else
                        doc.ShowNamedView2("*Back", (int)swStandardViews_e.swBackView);
                }

                // Select sketch with mark 0
                extDoc.SelectByID2(sketchName, "SKETCH", 0, 0, 0, false, 0, null, 0);

                // Append face using centroid coordinates with mark 1
                bool faceSelected = extDoc.SelectByID2("", "FACE", fpx, fpy, fpz, true, 1, null, 0);

                var selMgr2 = (SelectionMgr)doc.SelectionManager;
                int selCount = selMgr2.GetSelectedObjectCount2((int)swSelectOption_e.swSelectOptionDefault);
                int t1 = selCount >= 1 ? selMgr2.GetSelectedObjectType3(1, -1) : -1;
                int t2 = selCount >= 2 ? selMgr2.GetSelectedObjectType3(2, -1) : -1;

                var feat2 = fm.FeatureExtrusion2(
                    true, false, true,
                    (int)swEndConditions_e.swEndCondUpToSurface,
                    (int)swEndConditions_e.swEndCondBlind,
                    0.01, 0.01,
                    false, false, false, false,
                    1.74532925199433E-02, 1.74532925199433E-02,
                    false, false, false, false,
                    true, true, true,
                    (int)swEndConditions_e.swEndCondBlind,
                    0, false
                );
                ((SelectionMgr)doc.SelectionManager).EnableContourSelection = false;
                if (feat2 == null) throw new Exception($"DIAG: FeatureExtrusion2 null. SelCount={selCount}, T1={t1}, T2={t2}, faceSelected={faceSelected}");
                doc.ClearSelection2(true);
                return new { created = feat2.Name, type = "extrudeBossToSurface", surfaceName };
            }

            case "extrudeCutToSurface":
            {
                var doc = RequireActiveModel();
                var fm = (FeatureManager)doc.FeatureManager;
                var extDoc = (ModelDocExtension)doc.Extension;

                var sketchName = GetLastSketchName(doc);
                if (string.IsNullOrWhiteSpace(sketchName))
                    throw new Exception("extrudeCutToSurface: no sketch found — create and exit a sketch first");

                var surfaceName = GetString(input, "surfaceName", "");
                var normalX = GetDouble(input, "faceNormalX", 0);
                var normalY = GetDouble(input, "faceNormalY", 0);
                var normalZ = GetDouble(input, "faceNormalZ", 1);
                var flip = GetBool(input, "direction", false);

                if (string.IsNullOrWhiteSpace(surfaceName))
                    throw new Exception("extrudeCutToSurface requires surfaceName — call getFaces first to identify the target face");

                // Find target face
                Face2 targetFace = null;
                var partDoc = (PartDoc)doc;
                var bodies = partDoc.GetBodies2((int)swBodyType_e.swSolidBody, false) as object[];
                if (bodies != null)
                {
                    foreach (var b in bodies)
                    {
                        var body = b as Body2;
                        if (body == null) continue;
                        var faces = body.GetFaces() as object[];
                        if (faces == null) continue;
                        foreach (var f in faces)
                        {
                            var face = f as Face2;
                            if (face == null) continue;
                            var feat = face.GetFeature() as Feature;
                            if (feat == null || !string.Equals(feat.Name, surfaceName, StringComparison.OrdinalIgnoreCase)) continue;
                            double[] normal = face.Normal as double[];
                            if (normal == null || normal.Length < 3) continue;
                            if (Math.Abs(normal[0] - normalX) < 0.01 &&
                                Math.Abs(normal[1] - normalY) < 0.01 &&
                                Math.Abs(normal[2] - normalZ) < 0.01)
                            {
                                targetFace = face;
                                break;
                            }
                        }
                        if (targetFace != null) break;
                    }
                }

                if (targetFace == null)
                    throw new Exception($"extrudeCutToSurface: could not find face on feature '{surfaceName}' with the specified normal — call getFaces to verify");

                // Get face centroid
                double[] box = targetFace.GetBox() as double[];
                double[] faceNormal = targetFace.Normal as double[];
                double fpx = (box[0] + box[3]) / 2;
                double fpy = (box[1] + box[4]) / 2;
                double fpz = (box[2] + box[5]) / 2;

                // Set view to face the target face directly
                if (Math.Abs(faceNormal[0]) > 0.9)
                {
                    if (faceNormal[0] > 0)
                        doc.ShowNamedView2("*Right", (int)swStandardViews_e.swRightView);
                    else
                        doc.ShowNamedView2("*Left", (int)swStandardViews_e.swLeftView);
                }
                else if (Math.Abs(faceNormal[1]) > 0.9)
                {
                    if (faceNormal[1] > 0)
                        doc.ShowNamedView2("*Top", (int)swStandardViews_e.swTopView);
                    else
                        doc.ShowNamedView2("*Bottom", (int)swStandardViews_e.swBottomView);
                }
                else
                {
                    if (faceNormal[2] > 0)
                        doc.ShowNamedView2("*Front", (int)swStandardViews_e.swFrontView);
                    else
                        doc.ShowNamedView2("*Back", (int)swStandardViews_e.swBackView);
                }

                // Select sketch with mark 0
                extDoc.SelectByID2(sketchName, "SKETCH", 0, 0, 0, false, 0, null, 0);

                // Append face using centroid coordinates with mark 1
                bool faceSelected = extDoc.SelectByID2("", "FACE", fpx, fpy, fpz, true, 1, null, 0);

                var selMgr2 = (SelectionMgr)doc.SelectionManager;
                int selCount = selMgr2.GetSelectedObjectCount2((int)swSelectOption_e.swSelectOptionDefault);
                int t1 = selCount >= 1 ? selMgr2.GetSelectedObjectType3(1, -1) : -1;
                int t2 = selCount >= 2 ? selMgr2.GetSelectedObjectType3(2, -1) : -1;

                var feat2 = fm.FeatureCut4(
                    true, flip, true,
                    (int)swEndConditions_e.swEndCondUpToSurface,
                    (int)swEndConditions_e.swEndCondBlind,
                    0.01, 0.01,
                    false, false, false, false,
                    1.74532925199433E-02, 1.74532925199433E-02,
                    false, false, false, false,
                    false, true, true, true, true,
                    false, 0, 0, false, false
                );
                ((SelectionMgr)doc.SelectionManager).EnableContourSelection = false;
                if (feat2 == null) throw new Exception($"DIAG: FeatureCut4 null. SelCount={selCount}, T1={t1}, T2={t2}, faceSelected={faceSelected}");
                doc.ClearSelection2(true);
                return new { created = feat2.Name, type = "extrudeCutToSurface", surfaceName };
            }

            case "extrudeBossWithDraft":
            {
                var doc = RequireActiveModel();
                var depth = GetDouble(input, "depth", 0.01);
                var draftAngle = GetDouble(input, "draftAngle", 1.0) * Math.PI / 180.0;
                var flip = GetBool(input, "direction", false);
                var fm = (FeatureManager)doc.FeatureManager;

                EnsureSketchSelected(doc);

                var feat = fm.FeatureExtrusion2(
                    true,        // Sd: single direction
                    flip,        // Flip
                    false,       // Dir
                    (int)swEndConditions_e.swEndCondBlind,  // T1
                    (int)swEndConditions_e.swEndCondBlind,  // T2
                    depth,       // D1
                    0.01,        // D2
                    true,        // Dchk1: draft enabled direction 1
                    false,       // Dchk2
                    false,       // Ddir1: draft outward = false (inward taper)
                    false,       // Ddir2
                    draftAngle,  // Dang1: draft angle in radians
                    1.74532925199433E-02,  // Dang2
                    false, false, false, false,
                    true,   // Merge
                    true,   // UseFeatScope
                    true,   // UseAutoSelect
                    (int)swEndConditions_e.swEndCondBlind,
                    0,
                    false
                );
                if (feat == null) throw new Exception("Extrude boss with draft failed — check that a closed sketch profile is active");
                doc.ClearSelection2(true);
                return new { created = feat.Name, type = "extrudeBossWithDraft", depth, draftAngleDeg = draftAngle * 180 / Math.PI };
            }

            // ── Revolve ───────────────────────────────────────────────────────

            case "revolveBoss":
            {
                var doc = RequireActiveModel();
                var angle = GetDouble(input, "angle", 360) * Math.PI / 180.0;
                var axis = GetString(input, "axis", "");
                var fm = (FeatureManager)doc.FeatureManager;
                var ext = (ModelDocExtension)doc.Extension;

                // Find the active sketch name
                var sketchFeat = doc.FirstFeature() as Feature;
                string sketchName = "";
                while (sketchFeat != null)
                {
                    string typeName = sketchFeat.GetTypeName2();
                    if (typeName == "ProfileFeature" || typeName == "3DProfileFeature")
                        sketchName = sketchFeat.Name;
                    sketchFeat = sketchFeat.GetNextFeature() as Feature;
                }
                if (string.IsNullOrWhiteSpace(sketchName))
                    throw new Exception("revolveBoss: no sketch found");

                // Select sketch with mark 0
                doc.ClearSelection2(true);
                ext.SelectByID2(sketchName, "SKETCH", 0, 0, 0, false, 0, null, 0);

                // Find centerline name and select it with mark 16
                bool axisSelected = false;
                var sketchFeat2 = doc.FirstFeature() as Feature;
                while (sketchFeat2 != null)
                {
                    if (sketchFeat2.Name == sketchName)
                    {
                        var sk = sketchFeat2.GetSpecificFeature2() as Sketch;
                        if (sk != null)
                        {
                            object vSegs = sk.GetSketchSegments();
                            if (vSegs is object[] segs)
                            {
                                foreach (var s in segs)
                                {
                                    var skSeg = s as SketchSegment;
                                    if (skSeg == null) continue;
                                    if (skSeg.ConstructionGeometry)
                                    {
                                        string segName = skSeg.GetName() + "@" + sketchName;
                                        axisSelected = ext.SelectByID2(segName, "EXTSKETCHSEGMENT", 0, 0, 0, true, 16, null, 0);
                                        break;
                                    }
                                }
                            }
                        }
                        break;
                    }
                    sketchFeat2 = sketchFeat2.GetNextFeature() as Feature;
                }

                if (!axisSelected)
                    throw new Exception("revolveBoss: could not find centerline — ensure sketch has a construction geometry line as the axis");

                var feat = fm.FeatureRevolve2(
                    true, true, false, false, false, false,
                    0, 0,
                    angle, 0,
                    false, false,
                    0.00254, 0.00254,
                    0, 0, 0,
                    true, true, true
                );
                if (feat == null) throw new Exception("Revolve boss failed — ensure sketch profile is closed and has a centerline axis");
                doc.ClearSelection2(true);
                return new { created = feat.Name, type = "revolveBoss", angleDeg = angle * 180 / Math.PI };
            }

            case "revolveCut":
            {
                var doc = RequireActiveModel();
                var angle = GetDouble(input, "angle", 360) * Math.PI / 180.0;
                var axis = GetString(input, "axis", "");
                var fm = (FeatureManager)doc.FeatureManager;

                EnsureSketchSelected(doc);

                if (!string.IsNullOrWhiteSpace(axis))
                    SelectSketchSegmentByName(doc, axis);
                var feat = fm.FeatureRevolveCut2(
                    angle, false, 0,
                    (int)swRevolveType_e.swRevolveTypeOneDirection,
                    (int)swRevolveOptions_e.swRevolveOptionsNone,
                    true, true, true, true, false
                );
                if (feat == null) throw new Exception("Revolve cut failed — ensure sketch has a centerline axis");
                doc.ClearSelection2(true);
                return new { created = feat.Name, type = "revolveCut", angleDeg = angle * 180 / Math.PI };
            }

            case "revolveBossThinWall":
            {
                var doc = RequireActiveModel();
                var angle = GetDouble(input, "angle", 360) * Math.PI / 180.0;
                var axis = GetString(input, "axis", "");
                var thickness = GetDouble(input, "thickness", 0.002);
                var flip = GetBool(input, "direction", false);
                var fm = (FeatureManager)doc.FeatureManager;

                EnsureSketchSelected(doc);

                if (!string.IsNullOrWhiteSpace(axis))
                    SelectSketchSegmentByName(doc, axis);
                var feat = fm.FeatureRevolve2(
                    true, true, true, false, flip, false,
                    (int)swRevolveType_e.swRevolveTypeOneDirection,
                    (int)swRevolveType_e.swRevolveTypeOneDirection,
                    angle, 0,
                    false, false, 0, 0,
                    0, thickness, 0,
                    true, false, true
                );
                if (feat == null) throw new Exception("Revolve boss thin wall failed — ensure an open sketch profile and a centerline axis are active");
                doc.ClearSelection2(true);
                return new { created = feat.Name, type = "revolveBossThinWall", angleDeg = angle * 180 / Math.PI, thickness };
            }

            case "revolveBossBothDirections":
            {
                var doc = RequireActiveModel();
                var angle1 = GetDouble(input, "angle1", 180) * Math.PI / 180.0;
                var angle2 = GetDouble(input, "angle2", 180) * Math.PI / 180.0;
                var axis = GetString(input, "axis", "");
                var fm = (FeatureManager)doc.FeatureManager;

                EnsureSketchSelected(doc);

                if (!string.IsNullOrWhiteSpace(axis))
                    SelectSketchSegmentByName(doc, axis);
                var feat = fm.FeatureRevolve2(
                    false, true, false, false, false, false,
                    (int)swRevolveType_e.swRevolveTypeOneDirection,
                    (int)swRevolveType_e.swRevolveTypeOneDirection,
                    angle1, angle2,
                    false, false, 0, 0,
                    0, 0.001, 0.001,
                    true, false, true
                );
                if (feat == null) throw new Exception("Revolve boss both directions failed — ensure a closed sketch profile and a centerline axis are active");
                doc.ClearSelection2(true);
                return new { created = feat.Name, type = "revolveBossBothDirections", angle1Deg = angle1 * 180 / Math.PI, angle2Deg = angle2 * 180 / Math.PI };
            }

            // ── Holes ─────────────────────────────────────────────────────────

            case "simpleHole":
            {
                var doc        = RequireActiveModel();
                ExitSketchIfOpen(doc);
                var dia        = GetDouble(input, "diameter", 0.01);
                var depth      = GetDouble(input, "depth", 0.01);
                var throughAll = GetBool(input, "throughAll", false);
                var faceName   = GetString(input, "faceName", "");
                var fnx        = GetDouble(input, "faceNormalX", 0);
                var fny        = GetDouble(input, "faceNormalY", 0);
                var fnz        = GetDouble(input, "faceNormalZ", 0);
                Face2 targetFace = null;
                if (!string.IsNullOrWhiteSpace(faceName))
                    targetFace = SelectFaceForHole(doc, faceName, fnx, fny, fnz);
                if (targetFace == null)
                {
                    var selMgr = (SelectionMgr)doc.SelectionManager;
                    if (selMgr.GetSelectedObjectCount2(0) > 0)
                        targetFace = selMgr.GetSelectedObject6(1, 0) as Face2;
                }
                if (targetFace == null)
                    throw new Exception("Simple hole failed — provide faceName or select a face first");
                double[] n = (double[])targetFace.Normal;
                double[] pt = FindFaceCentroid(targetFace);
                doc.ClearSelection2(true);
                var ext = (ModelDocExtension)doc.Extension;
                ext.SelectByRay(
                    pt[0] + n[0] * 0.001, pt[1] + n[1] * 0.001, pt[2] + n[2] * 0.001,
                    -n[0], -n[1], -n[2],
                    0.001, (int)swSelectType_e.swSelFACES, false, 0, 0);
                var sm = SketchMgr(doc);
                sm.InsertSketch(true);
                sm.CreateCircleByRadius(0.03, 0.01, 0, dia / 2.0);
                sm.InsertSketch(true);
                var fm = (FeatureManager)doc.FeatureManager;
                int t1 = throughAll
                    ? (int)swEndConditions_e.swEndCondThroughAll
                    : (int)swEndConditions_e.swEndCondBlind;
                var feat = fm.FeatureCut4(
                    true, false, false, t1,
                    (int)swEndConditions_e.swEndCondBlind,
                    depth, 0.00254,
                    false, false, false, false,
                    1.74532925199433E-02, 1.74532925199433E-02,
                    false, false, false, false,
                    false, true, true, true, true, false,
                    (int)swEndConditions_e.swEndCondBlind, 0, false, false
                );
                ((SelectionMgr)doc.SelectionManager).EnableContourSelection = false;
                if (feat == null) throw new Exception("Simple hole failed — select a face point first");
                return new { created = feat.Name, type = "simpleHole", diameter = dia, depth, throughAll };
            }

            case "holeWizard":
            {
                var part       = RequirePartDoc();
                var doc        = (ModelDoc2)part;
                ExitSketchIfOpen(doc);
                var faceNameHw = GetString(input, "faceName", "");
                var fnxHw      = GetDouble(input, "faceNormalX", 0);
                var fnyHw      = GetDouble(input, "faceNormalY", 0);
                var fnzHw      = GetDouble(input, "faceNormalZ", 0);

                if (string.IsNullOrWhiteSpace(faceNameHw))
                    throw new Exception("holeWizard: faceName is required — call getFaces first to get the featureName");
                if (fnxHw == 0 && fnyHw == 0 && fnzHw == 0)
                    throw new Exception("holeWizard: faceNormalX/Y/Z is required — use the exact normalX/Y/Z values from getFaces output");
                if (!input.TryGetProperty("throughAll", out _))
                    throw new Exception("holeWizard: throughAll is required — pass true for through-holes or false for blind holes");

                bool throughAll = GetBool(input, "throughAll", false);
                var depth = GetDouble(input, "depth", 0.01);
                if (!throughAll && depth <= 0)
                    throw new Exception("holeWizard: depth is required when throughAll is false — specify the hole depth in meters");

                Face2 targetFace = SelectFaceForHole(doc, faceNameHw, fnxHw, fnyHw, fnzHw);
                if (targetFace == null)
                    throw new Exception("holeWizard: could not find face — verify faceName and faceNormalX/Y/Z match getFaces output exactly");

                doc.ClearSelection2(true);
                var sdHwFace = ((SelectionMgr)doc.SelectionManager).CreateSelectData();
                ((dynamic)targetFace).Select4(false, sdHwFace);
                var fm = (FeatureManager)doc.FeatureManager;

                var typeStr  = GetString(input, "type", "hole").Trim().ToLowerInvariant();
                var size     = GetString(input, "size", "M6");
                bool isTapType = typeStr == "tap" || typeStr == "thread";

                int hwHoleType, hwStandard, hwFastenerType;
                double hwRecessDepth;
                double hwV3, hwV4, hwV5, hwV6, hwV7, hwV8, hwV9, hwV10, hwV11, hwV12, hwV13, hwV14, hwV15;
                switch (typeStr)
                {
                    case "counterbore":
                        hwHoleType = 0; hwStandard = 13; hwFastenerType = 378;
                        hwRecessDepth = GetCounterboreDiameter(size);
                        if (hwRecessDepth < 0)
                            throw new Exception($"Counterbore size '{size}' is not supported. Supported sizes: M1.6, M2, M2.5, M3, M3.5, M4, M5, M6, M8, M10, M12, M14, M16, M18, M20, M22, M24, M27, M30, M33, M36, M39, M42, M45, M48, M52, M56, M60, M64");
                        hwV3 = -1; hwV4 = GetCounterboreDepth(size); hwV5 = 0.0005; hwV6 = 0; hwV7 = 1; hwV8 = 0; hwV9 = 0; hwV10 = 0; hwV11 = 0; hwV12 = 0; hwV13 = 0; hwV14 = 0; hwV15 = 0;
                        break;
                    case "countersink":
                        hwHoleType = 1; hwStandard = 8; hwFastenerType = 141;
                        hwRecessDepth = GetCounterboreDiameter(size);
                        hwV3 = -1; hwV4 = -1; hwV5 = 1.5707963267949; hwV6 = 0; hwV7 = 1; hwV8 = 0; hwV9 = 0; hwV10 = 0; hwV11 = 0; hwV12 = 0; hwV13 = -1; hwV14 = -1; hwV15 = -1;
                        break;
                    case "tap":
                    case "thread":
                        hwHoleType = 4; hwStandard = 8; hwFastenerType = 146;
                        hwRecessDepth = -1;
                        hwV3 = -1; hwV4 = -1; hwV5 = 0; hwV6 = 0; hwV7 = 0; hwV8 = 0; hwV9 = 0; hwV10 = 1; hwV11 = 1; hwV12 = 0; hwV13 = 0; hwV14 = -1; hwV15 = -1;
                        break;
                    default:
                        hwHoleType = 2; hwStandard = 8; hwFastenerType = 144;
                        hwRecessDepth = 0.0;
                        hwV3 = -1; hwV4 = 1; hwV5 = 0; hwV6 = -1; hwV7 = 1.5707963267949; hwV8 = 0; hwV9 = 0; hwV10 = 0; hwV11 = -1; hwV12 = -1; hwV13 = -1; hwV14 = -1; hwV15 = -1;
                        break;
                }

                int endType = throughAll
                    ? (int)swEndConditions_e.swEndCondThroughAll
                    : (int)swEndConditions_e.swEndCondBlind;

                if ((typeStr == "counterbore" || typeStr == "countersink") && !throughAll)
                    hwV8 = 2.05948851735331;

                if (isTapType && !throughAll)
                {
                    hwRecessDepth = 0.0025;
                    hwV4 = depth - 0.002;
                    hwV9 = 2.05948851735331;
                    hwV11 = 0;
                }

                var feat = fm.HoleWizard5(
                    hwHoleType, hwStandard, hwFastenerType, size,
                    (short)endType, hwRecessDepth, depth,
                    hwV3, hwV4, hwV5, hwV6, hwV7, hwV8, hwV9, hwV10, hwV11, hwV12, hwV13, hwV14, hwV15,
                    "", false, true, true, true, true, false
                );

                if (feat == null)
                    throw new Exception("holeWizard: feature creation failed — ensure the size/standard combination is valid");

                return new { created = feat.Name, type = typeStr, size, depth, throughAll };
            }

            case "holeWizardAtPoints":
            {
                var part = RequirePartDoc();
                var doc = (ModelDoc2)part;
                ExitSketchIfOpen(doc);
                var fm = (FeatureManager)doc.FeatureManager;

                var typeStr     = GetString(input, "type", "hole").Trim().ToLowerInvariant();
                var size        = GetString(input, "size", "M6");
                var faceNameHwP = GetString(input, "faceName", "");
                var fnxHwP      = GetDouble(input, "faceNormalX", 0);
                var fnyHwP      = GetDouble(input, "faceNormalY", 0);
                var fnzHwP      = GetDouble(input, "faceNormalZ", 0);

                if (string.IsNullOrWhiteSpace(faceNameHwP))
                    throw new Exception("holeWizardAtPoints: faceName is required — call getFaces first to get the featureName");
                if (fnxHwP == 0 && fnyHwP == 0 && fnzHwP == 0)
                    throw new Exception("holeWizardAtPoints: faceNormalX/Y/Z is required — use the exact normalX/Y/Z values from getFaces output");
                if (!input.TryGetProperty("throughAll", out _))
                    throw new Exception("holeWizardAtPoints: throughAll is required — pass true for through-holes or false for blind holes");

                bool throughAll = GetBool(input, "throughAll", false);
                var depth = GetDouble(input, "depth", 0.01);
                if (!throughAll && depth <= 0)
                    throw new Exception("holeWizardAtPoints: depth is required when throughAll is false — specify the hole depth in meters");

                if (!input.TryGetProperty("points", out var ptsEl) || ptsEl.ValueKind != JsonValueKind.Array)
                    throw new Exception("points array is required");
                var coords = new List<double>();
                foreach (var p in ptsEl.EnumerateArray())
                    if (p.ValueKind == JsonValueKind.Number) coords.Add(p.GetDouble());
                if (coords.Count < 2 || coords.Count % 2 != 0)
                    throw new Exception("points must be a flat array of [x1,y1, x2,y2, ...] pairs");

                bool isTapTypeP = typeStr == "tap" || typeStr == "thread";

                int hwHoleType3, hwStandard3, hwFastenerType3;
                double hwRecessDepth3;
                double hw3V3, hw3V4, hw3V5, hw3V6, hw3V7, hw3V8, hw3V9, hw3V10, hw3V11, hw3V12, hw3V13, hw3V14, hw3V15;
                switch (typeStr)
                {
                    case "counterbore":
                        hwHoleType3 = 0; hwStandard3 = 13; hwFastenerType3 = 378;
                        hwRecessDepth3 = GetCounterboreDiameter(size);
                        if (hwRecessDepth3 < 0)
                            throw new Exception($"Counterbore size '{size}' is not supported. Supported sizes: M1.6, M2, M2.5, M3, M3.5, M4, M5, M6, M8, M10, M12, M14, M16, M18, M20, M22, M24, M27, M30, M33, M36, M39, M42, M45, M48, M52, M56, M60, M64");
                        hw3V3 = -1; hw3V4 = GetCounterboreDepth(size); hw3V5 = 0.0005; hw3V6 = 0; hw3V7 = 1; hw3V8 = 0; hw3V9 = 0; hw3V10 = 0; hw3V11 = 0; hw3V12 = 0; hw3V13 = 0; hw3V14 = 0; hw3V15 = 0;
                        break;
                    case "countersink":
                        hwHoleType3 = 1; hwStandard3 = 8; hwFastenerType3 = 141;
                        hwRecessDepth3 = GetCounterboreDiameter(size);
                        hw3V3 = -1; hw3V4 = -1; hw3V5 = 1.5707963267949; hw3V6 = 0; hw3V7 = 1; hw3V8 = 0; hw3V9 = 0; hw3V10 = 0; hw3V11 = 0; hw3V12 = 0; hw3V13 = -1; hw3V14 = -1; hw3V15 = -1;
                        break;
                    case "tap":
                    case "thread":
                        hwHoleType3 = 4; hwStandard3 = 8; hwFastenerType3 = 146;
                        hwRecessDepth3 = -1;
                        hw3V3 = -1; hw3V4 = -1; hw3V5 = 0; hw3V6 = 0; hw3V7 = 0; hw3V8 = 0; hw3V9 = 0; hw3V10 = 1; hw3V11 = 1; hw3V12 = 0; hw3V13 = 0; hw3V14 = -1; hw3V15 = -1;
                        break;
                    default:
                        hwHoleType3 = 2; hwStandard3 = 8; hwFastenerType3 = 144;
                        hwRecessDepth3 = 0.0;
                        hw3V3 = -1; hw3V4 = 1; hw3V5 = 0; hw3V6 = -1; hw3V7 = 1.5707963267949; hw3V8 = 0; hw3V9 = 0; hw3V10 = 0; hw3V11 = -1; hw3V12 = -1; hw3V13 = -1; hw3V14 = -1; hw3V15 = -1;
                        break;
                }

                int endType = throughAll
                    ? (int)swEndConditions_e.swEndCondThroughAll
                    : (int)swEndConditions_e.swEndCondBlind;

                if ((typeStr == "counterbore" || typeStr == "countersink") && !throughAll)
                    hw3V8 = 2.05948851735331;

                if (isTapTypeP && !throughAll)
                {
                    hwRecessDepth3 = 0.0025;
                    hw3V4 = depth - 0.002;
                    hw3V9 = 2.05948851735331;
                    hw3V11 = 0;
                }

                Face2 selFaceHw = SelectFaceForHole(doc, faceNameHwP, fnxHwP, fnyHwP, fnzHwP);
                if (selFaceHw == null)
                    throw new Exception("holeWizardAtPoints: could not find face — verify faceName and faceNormalX/Y/Z match getFaces output exactly");

                doc.ClearSelection2(true);
                var sdHwP = ((SelectionMgr)doc.SelectionManager).CreateSelectData();
                ((dynamic)selFaceHw).Select4(false, sdHwP);

                var hwFeat = fm.HoleWizard5(
                    hwHoleType3, hwStandard3, hwFastenerType3, size,
                    (short)endType, hwRecessDepth3, depth,
                    hw3V3, hw3V4, hw3V5, hw3V6, hw3V7, hw3V8, hw3V9, hw3V10, hw3V11, hw3V12, hw3V13, hw3V14, hw3V15,
                    "", false, true, true, true, true, false
                );
                if (hwFeat == null)
                    throw new Exception("holeWizardAtPoints: feature creation failed — check face name, size, and standard");

                double faceCentroidX = 0, faceCentroidY = 0;
                var sketchSubFeat = hwFeat.GetFirstSubFeature() as Feature;
                if (sketchSubFeat != null)
                {
                    sketchSubFeat.Select2(false, 0);
                    doc.EditSketch();
                    var hwSketch = sketchSubFeat.GetSpecificFeature2() as Sketch;
                    if (hwSketch != null)
                    {
                        try
                        {
                            var sketchXform = hwSketch.ModelToSketchTransform as MathTransform;
                            if (sketchXform != null)
                            {
                                var pt = FindFaceCentroid2(selFaceHw);
                                var mathUtil = (MathUtility)swApp.GetMathUtility();
                                var mathPt = (MathPoint)mathUtil.CreatePoint(new double[] { pt[0], pt[1], pt[2] });
                                var skPt = (MathPoint)mathPt.MultiplyTransform(sketchXform);
                                double[] skCoords = skPt.ArrayData as double[];
                                if (skCoords != null && skCoords.Length >= 2)
                                {
                                    faceCentroidX = skCoords[0];
                                    faceCentroidY = skCoords[1];
                                }
                            }
                        }
                        catch { }

                        var selMgrHw2 = (SelectionMgr)doc.SelectionManager;
                        var existingPts = hwSketch.GetSketchPoints2() as object[];
                        if (existingPts != null)
                        {
                            foreach (var spo in existingPts)
                            {
                                selMgrHw2.AddSelectionListObject(spo, null);
                                doc.EditDelete();
                            }
                        }
                    }
                    var smHwEdit = SketchMgr(doc);
                    for (int pi = 0; pi < coords.Count; pi += 2)
                        smHwEdit.CreatePoint(coords[pi], coords[pi + 1], 0);
                    smHwEdit.InsertSketch(true);
                }

                return new
                {
                    created    = hwFeat.Name,
                    type       = typeStr,
                    size,
                    depth,
                    throughAll,
                    pointCount = coords.Count / 2,
                    faceCentroidX,
                    faceCentroidY
                };
            }

            case "addExternalThread":
            {
                var doc  = RequireActiveModel();
                ExitSketchIfOpen(doc);
                var size        = GetString(input, "size", "M6");
                var depth       = GetDouble(input, "depth", 0.01);
                var featureName = GetString(input, "featureName", "");
                var fm    = (FeatureManager)doc.FeatureManager;
                int standard = size.TrimStart().StartsWith("M", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                if (!string.IsNullOrWhiteSpace(featureName))
                {
                    doc.ClearSelection2(true);
                    var ext2 = (ModelDocExtension)doc.Extension;
                    var feat2f = FindFeatureByName(doc, featureName);
                    if (feat2f != null)
                    {
                        object vFacT = feat2f.GetFaces();
                        if (vFacT is object[] facArrT)
                        {
                            foreach (var fobj in facArrT)
                            {
                                var face = fobj as Face2;
                                if (face == null) continue;
                                var surf = face.GetSurface() as Surface;
                                if (surf == null || !surf.IsCylinder()) continue;
                                double[] cp = surf.CylinderParams as double[];
                                if (cp == null || cp.Length < 7) continue;
                                double nxc = cp[3], nyc = cp[4], nzc = cp[5];
                                double r = cp[6];
                                double perpX = 1.0, perpY = 0.0, perpZ = 0.0;
                                double dotv = perpX*nxc + perpY*nyc + perpZ*nzc;
                                perpX -= dotv*nxc; perpY -= dotv*nyc; perpZ -= dotv*nzc;
                                double plen = Math.Sqrt(perpX*perpX + perpY*perpY + perpZ*perpZ);
                                if (plen < 1e-9) { perpX = 0; perpY = 0; perpZ = 1; plen = 1; }
                                perpX /= plen; perpY /= plen; perpZ /= plen;
                                object vEdgesT = face.GetEdges();
                                if (!(vEdgesT is object[] edgesT)) continue;
                                int edgesSelected = 0;
                                foreach (var eobj in edgesT)
                                {
                                    var edge = eobj as Edge;
                                    if (edge == null) continue;
                                    var edgeCurve = edge.GetCurve() as Curve;
                                    if (edgeCurve == null || !edgeCurve.IsCircle()) continue;
                                    double[] ePt = edgeCurve.Evaluate2(0, 1) as double[];
                                    if (ePt == null || ePt.Length < 3) continue;
                                    double ex = ePt[0] + perpX * (r + 0.001);
                                    double ey = ePt[1] + perpY * (r + 0.001);
                                    double ez = ePt[2] + perpZ * (r + 0.001);
                                    bool hit = ext2.SelectByRay(
                                        ex, ey, ez, -perpX, -perpY, -perpZ,
                                        r * 0.1, (int)swSelectType_e.swSelEDGES, edgesSelected > 0, 0, 0);
                                    if (hit) edgesSelected++;
                                }
                                if (edgesSelected > 0) break;
                            }
                        }
                    }
                }
                double threadDia = ResolveThreadDiameter(size);
                string threadSizeStr = ResolveThreadSizeString(size);
                var feat = fm.InsertCosmeticThread2((short)standard, threadDia, depth, threadSizeStr);
                if (feat == null) throw new Exception(
                    "addExternalThread failed — ensure a cylindrical face is selected and the size is valid");
                return new { created = feat.Name, type = "addExternalThread", size, depth };
            }

            case "simpleHoleAtPoint":
            {
                var doc      = RequireActiveModel();
                ExitSketchIfOpen(doc);
                var x        = GetDouble(input, "x", 0);
                var y        = GetDouble(input, "y", 0);
                var dia      = GetDouble(input, "diameter", 0.01);
                var depth    = GetDouble(input, "depth", 0.01);
                var through  = GetBool(input, "throughAll", false);
                var faceName = GetString(input, "faceName", "");
                var fnx4     = GetDouble(input, "faceNormalX", 0);
                var fny4     = GetDouble(input, "faceNormalY", 0);
                var fnz4     = GetDouble(input, "faceNormalZ", 0);
                Face2 targetFace4 = null;
                if (!string.IsNullOrWhiteSpace(faceName))
                    targetFace4 = SelectFaceForHole(doc, faceName, fnx4, fny4, fnz4);
                if (targetFace4 == null)
                {
                    var selMgr4 = (SelectionMgr)doc.SelectionManager;
                    if (selMgr4.GetSelectedObjectCount2(0) > 0)
                        targetFace4 = selMgr4.GetSelectedObject6(1, 0) as Face2;
                }
                if (targetFace4 == null)
                    throw new Exception("simpleHoleAtPoint failed — provide faceName or select a face first");
                double[] fn4 = (double[])targetFace4.Normal;
                double[] fp4 = FindFaceCentroid(targetFace4);
                doc.ClearSelection2(true);
                doc.ForceRebuild3(false);
                var ext4 = (ModelDocExtension)doc.Extension;
                bool hitFace4 = ext4.SelectByRay(
                    fp4[0] + fn4[0] * 0.001, fp4[1] + fn4[1] * 0.001, fp4[2] + fn4[2] * 0.001,
                    -fn4[0], -fn4[1], -fn4[2],
                    0.001, (int)swSelectType_e.swSelFACES, false, 0, 0);
                if (!hitFace4)
                {
                    var sd4 = ((SelectionMgr)doc.SelectionManager).CreateSelectData();
                    ((dynamic)targetFace4).Select4(false, sd4);
                }
                var sm4 = SketchMgr(doc);
                sm4.InsertSketch(true);
                sm4.CreateCircleByRadius(x, y, 0, dia / 2.0);
                sm4.InsertSketch(true);
                var circleSketchName = GetLastSketchName(doc);
                if (!string.IsNullOrWhiteSpace(circleSketchName))
                    SelectSketchByName(doc, circleSketchName);
                var fm4 = (FeatureManager)doc.FeatureManager;
                int t1 = through
                    ? (int)swEndConditions_e.swEndCondThroughAll
                    : (int)swEndConditions_e.swEndCondBlind;
                var feat = fm4.FeatureCut4(
                    true, false, false, t1,
                    (int)swEndConditions_e.swEndCondBlind,
                    depth, 0.00254,
                    false, false, false, false,
                    1.74532925199433E-02, 1.74532925199433E-02,
                    false, false, false, false,
                    false, true, true, true, true, false,
                    (int)swEndConditions_e.swEndCondBlind, 0, false, false
                );
                ((SelectionMgr)doc.SelectionManager).EnableContourSelection = false;
                if (feat == null) throw new Exception("simpleHoleAtPoint failed — check face name and coordinates");
                return new { created = feat.Name, type = "simpleHoleAtPoint", x, y, diameter = dia, depth, throughAll = through };
            }

            // ── Form Features ─────────────────────────────────────────────────

            case "fillet":
            {
                var doc = RequireActiveModel();
                ExitSketchIfOpen(doc);
                var radius = GetDouble(input, "radius", 0.001);
                var fm = (FeatureManager)doc.FeatureManager;
                object nullArr = null;
                var radArr = new double[] { radius };
                var result = fm.FeatureFillet3(
                    (int)swFeatureFilletOptions_e.swFeatureFilletUniformRadius,
                    radius, radius, 0.5,
                    (int)swFeatureFilletType_e.swFeatureFilletType_Simple,
                    (int)swFilletOverFlowType_e.swFilletOverFlowType_KeepEdge,
                    0,
                    radArr, nullArr, nullArr, nullArr, nullArr, nullArr, nullArr
                );
                var feat = result as Feature;
                if (feat == null) throw new Exception("Fillet failed — select edges first using selectEdgeByPoint or selectEdge");
                return new { created = feat.Name, type = "fillet", radius };
            }

            case "filletAllEdges":
            {
                var part = RequirePartDoc();
                var doc = (ModelDoc2)part;
                ExitSketchIfOpen(doc);
                var radius = GetDouble(input, "radius", 0.001);
                object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
                if (!(vBodies is object[] bodies) || bodies.Length == 0)
                    throw new Exception("No solid bodies found");
                doc.ClearSelection2(true);
                var selMgr = (SelectionMgr)doc.SelectionManager;
                var selectData = selMgr.CreateSelectData();
                int selectedCount = 0;
                foreach (Body2 body in bodies)
                {
                    if (body == null) continue;
                    object vEdges = body.GetEdges();
                    if (!(vEdges is object[] edges)) continue;
                    foreach (var edgeObj in edges)
                    {
                        if (!(edgeObj is Edge edgeEl)) continue;
                        try
                        {
                            bool ok = ((dynamic)edgeEl).Select4(true, selectData);
                            if (ok) selectedCount++;
                        }
                        catch { }
                    }
                }
                if (selectedCount == 0)
                    throw new Exception("Could not select any edges — ensure the part has solid geometry");
                var edgesSelectedBeforeFillet = selectedCount;
                var fm = (FeatureManager)doc.FeatureManager;
                object nullArr = null;
                var radArr = new double[] { radius };
                var result = fm.FeatureFillet3(
                    (int)swFeatureFilletOptions_e.swFeatureFilletUniformRadius,
                    radius, radius, 0.5,
                    (int)swFeatureFilletType_e.swFeatureFilletType_Simple,
                    (int)swFilletOverFlowType_e.swFilletOverFlowType_Default,
                    0,
                    radArr, nullArr, nullArr, nullArr, nullArr, nullArr, nullArr
                );
                var feat = result as Feature;
                if (feat == null)
                    throw new Exception($"filletAllEdges: FeatureFillet3 failed after selecting {edgesSelectedBeforeFillet} edges — check geometry for conflicts");
                return new { created = feat.Name, type = "filletAllEdges", radius, edgesSelected = edgesSelectedBeforeFillet };
            }

            case "chamfer":
            {
                var doc = RequireActiveModel();
                ExitSketchIfOpen(doc);
                var distance = GetDouble(input, "distance", 0.001);
                var angle = GetDouble(input, "angle", 45) * Math.PI / 180.0;
                var fm = (FeatureManager)doc.FeatureManager;
                var feat = fm.InsertFeatureChamfer(
                    0,
                    (int)swChamferType_e.swChamferAngleDistance,
                    distance, angle, 0, 0, 0, 0
                );
                if (feat == null) throw new Exception("Chamfer failed — select edges first using selectEdgeByPoint or selectEdge");
                return new { created = feat.Name, type = "chamfer", distance, angleDeg = angle * 180 / Math.PI };
            }

            case "shell":
            {
                var doc = RequireActiveModel();
                ExitSketchIfOpen(doc);
                var thickness = GetDouble(input, "thickness", 0.001);
                var openFaceName = GetString(input, "openFaceName", "");
                var fnx = GetDouble(input, "openFaceNormalX", 0);
                var fny = GetDouble(input, "openFaceNormalY", 0);
                var fnz = GetDouble(input, "openFaceNormalZ", 0);
                doc.ClearSelection2(true);
                if (!string.IsNullOrWhiteSpace(openFaceName))
                {
                    var face = SelectFaceForHole(doc, openFaceName, fnx, fny, fnz);
                    if (face == null)
                        throw new Exception("shell: could not find the specified open face — check openFaceName and normal direction");
                }
                var shellNames = new HashSet<string>();
                Feature shellScan = GetFirstFeature(doc);
                while (shellScan != null) { shellNames.Add(shellScan.Name); shellScan = (Feature)shellScan.GetNextFeature(); }
                doc.InsertFeatureShell(thickness, false);
                doc.ForceRebuild3(false);
                Feature shellWalk = GetFirstFeature(doc);
                Feature shellFeat = null;
                while (shellWalk != null)
                {
                    if (!shellNames.Contains(shellWalk.Name))
                        shellFeat = shellWalk;
                    shellWalk = (Feature)shellWalk.GetNextFeature();
                }
                if (shellFeat == null) throw new Exception("Shell feature not found after creation");
                return new { created = shellFeat.Name, type = "shell", thickness };
            }

            case "draft":
            {
                var doc = RequireActiveModel();
                ExitSketchIfOpen(doc);
                var angle = GetDouble(input, "angle", 1) * Math.PI / 180.0;
                var neutralFaceNormalX = GetDouble(input, "neutralFaceNormalX", 0);
                var neutralFaceNormalY = GetDouble(input, "neutralFaceNormalY", 0);
                var neutralFaceNormalZ = GetDouble(input, "neutralFaceNormalZ", 1);
                var ext2 = (ModelDocExtension)doc.Extension;

                doc.ClearSelection2(true);

                // Step 1: select neutral face with mark 1
                bool neutralSelected = SelectFaceByNormal(doc, neutralFaceNormalX, neutralFaceNormalY, neutralFaceNormalZ, false, 1);
                if (!neutralSelected)
                    throw new Exception("draft: could not select neutral face — provide neutralFaceNormalX/Y/Z matching the neutral face normal from getFaces");

                // Step 2: select draft faces with mark 2 via flat face1X/Y/Z ... face6X/Y/Z parameters
                for (int fi = 1; fi <= 6; fi++)
                {
                    bool hasX = input.TryGetProperty($"face{fi}X", out _);
                    bool hasY = input.TryGetProperty($"face{fi}Y", out _);
                    bool hasZ = input.TryGetProperty($"face{fi}Z", out _);
                    if (!hasX && !hasY && !hasZ) continue;
                    double fnx = GetDouble(input, $"face{fi}X", 0);
                    double fny = GetDouble(input, $"face{fi}Y", 0);
                    double fnz = GetDouble(input, $"face{fi}Z", 0);
                    SelectFaceByNormal(doc, fnx, fny, fnz, true, 2);
                }

                var fm = (FeatureManager)doc.FeatureManager;
                var feat = fm.InsertMultiFaceDraft(angle, false, false,
                    (int)swDraftFacePropagationType_e.swFacePropNone, false, false);

                if (feat == null)
                {
                    var smDiag = (SelectionMgr)doc.SelectionManager;
                    int selCount = smDiag.GetSelectedObjectCount2(-1);
                    var diagItems = new List<string>();
                    for (int di = 1; di <= selCount; di++)
                    {
                        int selType = smDiag.GetSelectedObjectType3(di, -1);
                        int selMark = smDiag.GetSelectedObjectMark(di);
                        diagItems.Add($"item{di}: type={selType} mark={selMark}");
                    }
                    throw new Exception($"Draft failed — selection state: {string.Join(", ", diagItems)}");
                }

                return new { created = feat.Name, type = "draft", angleDeg = angle * 180 / Math.PI };
            }

            case "dome":
            {
                var doc    = RequireActiveModel();
                ExitSketchIfOpen(doc);
                var radius = GetDouble(input, "radius", 0.01);
                var selMgrD = (SelectionMgr)doc.SelectionManager;
                Face2 dFace = selMgrD.GetSelectedObjectCount2(0) > 0
                    ? selMgrD.GetSelectedObject6(1, 0) as Face2
                    : null;
                doc.ClearSelection2(true);
                if (dFace != null)
                {
                    double[] dBox = dFace.GetBox() as double[];
                    if (dBox != null && dBox.Length >= 6)
                    {
                        double dcx = (dBox[0] + dBox[3]) / 2;
                        double dcy = (dBox[1] + dBox[4]) / 2;
                        double dcz = (dBox[2] + dBox[5]) / 2;
                        double[] dn = dFace.Normal as double[];
                        if (dn != null && dn.Length >= 3)
                        {
                            double dox = dcx + dn[0] * 0.01;
                            double doy = dcy + dn[1] * 0.01;
                            double doz = dcz + dn[2] * 0.01;
                            var extD = (ModelDocExtension)doc.Extension;
                            extD.SelectByRay(dox, doy, doz, -dn[0], -dn[1], -dn[2], 0.001,
                                (int)swSelectType_e.swSelFACES, false, 1, 0);
                        }
                    }
                }
                Feature fBefore = GetFirstFeature(doc);
                Feature lastBefore = null;
                while (fBefore != null) { lastBefore = fBefore; fBefore = (Feature)fBefore.GetNextFeature(); }
                doc.InsertDome(radius, false, false);
                doc.ForceRebuild3(false);
                Feature fAfter = GetFirstFeature(doc);
                Feature lastAfter = null;
                while (fAfter != null) { lastAfter = fAfter; fAfter = (Feature)fAfter.GetNextFeature(); }
                if (lastAfter == null || lastAfter == lastBefore)
                    throw new Exception("dome failed — ensure a planar face is selected");
                return new { created = lastAfter.Name, type = "dome", radius };
            }

            case "filletVariable":
            {
                var doc = RequireActiveModel();
                ExitSketchIfOpen(doc);
                if (!input.TryGetProperty("radiusPoints", out var rpEl) || rpEl.ValueKind != JsonValueKind.Array)
                    throw new Exception("radiusPoints array is required");
                var radList = new List<double>();
                foreach (var rp in rpEl.EnumerateArray())
                    if (rp.ValueKind == JsonValueKind.Number) radList.Add(rp.GetDouble());
                if (radList.Count == 0) throw new Exception("radiusPoints must contain at least one radius value");
                var fm = (FeatureManager)doc.FeatureManager;
                object nullArr = null;
                var radArr = radList.ToArray();
                var result = fm.FeatureFillet3(
                    (int)swFeatureFilletOptions_e.swFeatureFilletUniformRadius,
                    radList[0], radList[radList.Count - 1], 0.5,
                    (int)swFeatureFilletType_e.swFeatureFilletType_Simple,
                    (int)swFilletOverFlowType_e.swFilletOverFlowType_Default,
                    0,
                    radArr, nullArr, nullArr, nullArr, nullArr, nullArr, nullArr
                );
                var feat = result as Feature;
                if (feat == null) throw new Exception("Variable fillet failed — select an edge first using selectEdgeByPoint or selectEdge");
                return new { created = feat.Name, type = "filletVariable", radiusCount = radList.Count };
            }

            case "filletFace":
            {
                var doc = RequireActiveModel();
                ExitSketchIfOpen(doc);
                var radius = GetDouble(input, "radius", 0.001);
                doc.ClearSelection2(true);
                bool hasN1 = ReadNormalFromJson(input, "face1Normal", out double f1x, out double f1y, out double f1z);
                bool hasN2 = ReadNormalFromJson(input, "face2Normal", out double f2x, out double f2y, out double f2z);
                if (hasN1) SelectFaceByNormal(doc, f1x, f1y, f1z, false, 2);
                else
                {
                    var fn = GetString(input, "face1", "");
                    if (!string.IsNullOrWhiteSpace(fn))
                        ((ModelDocExtension)doc.Extension).SelectByID2(fn, "FACE", 0, 0, 0, false, 2, null, 0);
                }
                if (hasN2) SelectFaceByNormal(doc, f2x, f2y, f2z, true, 4);
                else
                {
                    var fn = GetString(input, "face2", "");
                    if (!string.IsNullOrWhiteSpace(fn))
                        ((ModelDocExtension)doc.Extension).SelectByID2(fn, "FACE", 0, 0, 0, true, 4, null, 0);
                }
                var selMgrFF = (SelectionMgr)doc.SelectionManager;
                var face1Obj = selMgrFF.GetSelectedObject6(1, 2) as Face2;
                var face2Obj = selMgrFF.GetSelectedObject6(1, 4) as Face2;
                if (face1Obj == null || face2Obj == null)
                    throw new Exception("Face fillet failed — check face names");
                var fm = (FeatureManager)doc.FeatureManager;
                var featData = fm.CreateDefinition((int)swFeatureNameID_e.swFmFillet) as ISimpleFilletFeatureData2;
                if (featData == null)
                    throw new Exception("Face fillet failed — CreateDefinition returned null");
                featData.Initialize((int)swSimpleFilletType_e.swFaceFillet);
                featData.DefaultRadius = radius;
                featData.OverflowType = (int)swFilletOverFlowType_e.swFilletOverFlowType_Default;
                object[] facesSet0 = new object[] { face1Obj };
                object[] facesSet1 = new object[] { face2Obj };
                object[] facesSet2 = new object[] { face2Obj };
                featData.SetFaces(0, (object)facesSet0);
                featData.SetFaces(1, (object)facesSet1);
                featData.SetFaces(2, (object)facesSet2);
                var feat = fm.CreateFeature(featData) as Feature;
                if (feat == null) throw new Exception("Face fillet failed — check face names");
                return new { created = feat.Name, type = "filletFace", radius };
            }

            case "filletFullRound":
            {
                var doc = RequireActiveModel();
                ExitSketchIfOpen(doc);
                doc.ClearSelection2(true);
                bool hn1 = ReadNormalFromJson(input, "sideFace1Normal",   out double s1x, out double s1y, out double s1z);
                bool hn2 = ReadNormalFromJson(input, "centerFaceNormal",  out double cfx, out double cfy, out double cfz);
                bool hn3 = ReadNormalFromJson(input, "sideFace2Normal",   out double s2x, out double s2y, out double s2z);
                var ext2 = (ModelDocExtension)doc.Extension;
                if (hn1) SelectFaceByNormal(doc, s1x, s1y, s1z, false, 1);
                else
                {
                    var fn = GetString(input, "sideFace1", "");
                    if (!string.IsNullOrWhiteSpace(fn)) ext2.SelectByID2(fn, "FACE", 0, 0, 0, false, 1, null, 0);
                }
                if (hn2) SelectFaceByNormal(doc, cfx, cfy, cfz, true, 2);
                else
                {
                    var fn = GetString(input, "centerFace", "");
                    if (!string.IsNullOrWhiteSpace(fn)) ext2.SelectByID2(fn, "FACE", 0, 0, 0, true, 2, null, 0);
                }
                if (hn3) SelectFaceByNormal(doc, s2x, s2y, s2z, true, 4);
                else
                {
                    var fn = GetString(input, "sideFace2", "");
                    if (!string.IsNullOrWhiteSpace(fn)) ext2.SelectByID2(fn, "FACE", 0, 0, 0, true, 4, null, 0);
                }

                var fm = (FeatureManager)doc.FeatureManager;
                object nullArr = null;
                var radArr = new double[] { 0.001 }; // radius ignored for full round but required
                var result = fm.FeatureFillet3(
                    0,
                    0.001, 0.001, 0.5,
                    (int)swFeatureFilletType_e.swFeatureFilletType_FullRound,
                    (int)swFilletOverFlowType_e.swFilletOverFlowType_Default,
                    0,
                    radArr, nullArr, nullArr, nullArr, nullArr, nullArr, nullArr
                );
                var feat = result as Feature;
                if (feat == null) throw new Exception("Full round fillet failed — check face names and selections");
                return new { created = feat.Name, type = "filletFullRound" };
            }

            case "shellMultiThickness":
            {
                var doc = RequireActiveModel();
                ExitSketchIfOpen(doc);
                var defaultThickness = GetDouble(input, "defaultThickness", 0.002);

                // faceOverrides: array of { faceName, thickness } objects
                var overrideList = new List<(string face, double thickness)>();
                if (input.TryGetProperty("faceOverrides", out var foEl) && foEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var fo in foEl.EnumerateArray())
                    {
                        if (fo.ValueKind != JsonValueKind.Object) continue;
                        var fn = GetString(fo, "faceName", "");
                        var ft = GetDouble(fo, "thickness", defaultThickness);
                        if (!string.IsNullOrWhiteSpace(fn)) overrideList.Add((fn, ft));
                    }
                }

                doc.ClearSelection2(true);
                var ext2 = (ModelDocExtension)doc.Extension;

                // Select open faces (mark=1) — the faces to remove/leave open
                // Select override faces (mark=2) with their individual thicknesses
                // For simplicity: open faces are selected with mark=1,
                // thickness override faces with mark=2
                foreach (var (fn, _) in overrideList)
                    ext2.SelectByID2(fn, "FACE", 0, 0, 0, true, 2, null, 0);

                doc.InsertFeatureShell(defaultThickness, false);
                doc.ForceRebuild3(false);
                return new
                {
                    created = "Shell",
                    type = "shellMultiThickness",
                    defaultThickness,
                    overrideCount = overrideList.Count
                };
            }

            case "wrap":
            {
                var doc = RequireActiveModel();
                var sketchName = GetString(input, "sketchName", "");
                var faceNames  = GetStringArray(input, "faceNames");
                var wrapType   = GetString(input, "wrapType", "emboss").Trim().ToLowerInvariant();
                if (string.IsNullOrWhiteSpace(sketchName)) throw new Exception("sketchName is required");
                bool hasFaceCentroid = input.TryGetProperty("faceCentroid", out var _fc) && _fc.ValueKind == JsonValueKind.Object;
                if (faceNames.Length == 0 && !hasFaceCentroid) throw new Exception("faceNames or faceCentroid is required");

                doc.ClearSelection2(true);
                var ext2 = (ModelDocExtension)doc.Extension;
                ext2.SelectByID2(sketchName, "SKETCH", 0, 0, 0, false, 4, null, 0);
                bool wrapFaceSelected = false;
                if (ReadNormalFromJson(input, "faceNormal", out double wfnx, out double wfny, out double wfnz)
                    && input.TryGetProperty("faceCentroid", out var wfc) && wfc.ValueKind == JsonValueKind.Object)
                {
                    double wcx = wfc.TryGetProperty("x", out var wx) ? wx.GetDouble() : 0;
                    double wcy = wfc.TryGetProperty("y", out var wy) ? wy.GetDouble() : 0;
                    double wcz = wfc.TryGetProperty("z", out var wz) ? wz.GetDouble() : 0;
                    double wox = wcx + wfnx * 0.01;
                    double woy = wcy + wfny * 0.01;
                    double woz = wcz + wfnz * 0.01;
                    wrapFaceSelected = ext2.SelectByRay(wox, woy, woz, -wfnx, -wfny, -wfnz, 0.001,
                        (int)swSelectType_e.swSelFACES, true, 1, 0);
                }
                if (!wrapFaceSelected)
                {
                    foreach (var fn in faceNames)
                        ext2.SelectByID2(fn, "FACE", 0, 0, 0, true, 1, null, 0);
                }

                // Map wrapType to swWrapSketchType_e
                int wrapTypeInt;
                switch (wrapType)
                {
                    case "deboss": wrapTypeInt = (int)swWrapSketchType_e.swWrapSketchType_Emboss; break; // deboss = emboss reversed
                    case "scribe": wrapTypeInt = (int)swWrapSketchType_e.swWrapSketchType_Scribe; break;
                    default:       wrapTypeInt = (int)swWrapSketchType_e.swWrapSketchType_Emboss; break;
                }

                var fm = (FeatureManager)doc.FeatureManager;
                // InsertWrapFeature2(WrapType, Thickness, ReverseDir, Method, MeshDensity)
                var feat = fm.InsertWrapFeature2(wrapTypeInt, 0.00254, wrapType == "deboss", 0, 1);
                if (feat == null) throw new Exception("Wrap failed — ensure the sketch is flat and the face is cylindrical or conical");
                return new { created = feat.Name, type = "wrap", sketchName, wrapType, faceCount = faceNames.Length };
            }

           // ── Patterns ──────────────────────────────────────────────────────

            case "linearPattern":
            {
                var doc = RequireActiveModel();
                ExitSketchIfOpen(doc);
                var featureName  = GetString(input, "featureName", "");
                var featureNames = GetStringArray(input, "featureNames");
                var dir1Str      = GetString(input, "direction1", "").ToUpperInvariant();
                var count1       = GetInt(input, "count1", 2);
                var spacing1     = GetDouble(input, "spacing1", 0.025);
                var dir2Str      = GetString(input, "direction2", "").ToUpperInvariant();
                var count2       = GetInt(input, "count2", 1);
                var spacing2     = GetDouble(input, "spacing2", 0.025);

                // Resolve direction 1 as a signed unit vector
                double tx1, ty1, tz1;
                if (!string.IsNullOrWhiteSpace(dir1Str))
                {
                    bool neg1 = dir1Str.StartsWith("-");
                    string d1 = dir1Str.TrimStart('-');
                    double sign1 = neg1 ? -1 : 1;
                    tx1 = d1 == "X" ? sign1 : 0;
                    ty1 = d1 == "Y" ? sign1 : 0;
                    tz1 = d1 == "Z" ? sign1 : 0;
                }
                else
                {
                    tx1 = GetDouble(input, "directionX1", 1);
                    ty1 = GetDouble(input, "directionY1", 0);
                    tz1 = GetDouble(input, "directionZ1", 0);
                }
                double len1 = Math.Sqrt(tx1*tx1 + ty1*ty1 + tz1*tz1);
                if (len1 < 1e-10) throw new Exception("linearPattern: direction1 vector is zero length");
                double signedTx1 = tx1 / len1;
                double signedTy1 = ty1 / len1;
                double signedTz1 = tz1 / len1;

                // Resolve direction 2
                bool hasDir2 = (!string.IsNullOrWhiteSpace(dir2Str) ||
                                input.TryGetProperty("directionX2", out _)) && count2 > 1;
                double signedTx2 = 0, signedTy2 = 0, signedTz2 = 0;
                if (hasDir2)
                {
                    double tx2, ty2, tz2;
                    if (!string.IsNullOrWhiteSpace(dir2Str))
                    {
                        bool neg2 = dir2Str.StartsWith("-");
                        string d2 = dir2Str.TrimStart('-');
                        double sign2 = neg2 ? -1 : 1;
                        tx2 = d2 == "X" ? sign2 : 0;
                        ty2 = d2 == "Y" ? sign2 : 0;
                        tz2 = d2 == "Z" ? sign2 : 0;
                    }
                    else
                    {
                        tx2 = GetDouble(input, "directionX2", 0);
                        ty2 = GetDouble(input, "directionY2", 1);
                        tz2 = GetDouble(input, "directionZ2", 0);
                    }
                    double len2 = Math.Sqrt(tx2*tx2 + ty2*ty2 + tz2*tz2);
                    if (len2 < 1e-10) throw new Exception("linearPattern: direction2 vector is zero length");
                    signedTx2 = tx2 / len2;
                    signedTy2 = ty2 / len2;
                    signedTz2 = tz2 / len2;
                }

                // Find best matching edge using vertex-based direction, select via SelectByRay
                bool SelectEdgeAlongVector(double ex, double ey, double ez, int mark,
                    out double actualDx, out double actualDy, out double actualDz)
                {
                    actualDx = 0; actualDy = 0; actualDz = 0;
                    var part = doc as PartDoc;
                    if (part == null) return false;
                    object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, false);
                    if (!(vBodies is object[] bodies)) return false;
                    Edge bestEdge = null;
                    double bestDot = 0.95;
                    double bestDx = 0, bestDy = 0, bestDz = 0;
                    double bestMx = 0, bestMy = 0, bestMz = 0;
                    foreach (Body2 body in bodies)
                    {
                        if (body == null) continue;
                        object vEdges = body.GetEdges();
                        if (!(vEdges is object[] edges)) continue;
                        foreach (var eo in edges)
                        {
                            if (!(eo is Edge edge)) continue;
                            var curve = edge.GetCurve() as Curve;
                            if (curve == null || !curve.IsLine()) continue;
                            var sv = edge.GetStartVertex() as Vertex;
                            var ev2 = edge.GetEndVertex() as Vertex;
                            if (sv == null || ev2 == null) continue;
                            double[] sp = sv.GetPoint() as double[];
                            double[] ep2 = ev2.GetPoint() as double[];
                            if (sp == null || ep2 == null || sp.Length < 3 || ep2.Length < 3) continue;
                            double dx = ep2[0] - sp[0];
                            double dy = ep2[1] - sp[1];
                            double dz = ep2[2] - sp[2];
                            double elen = Math.Sqrt(dx*dx + dy*dy + dz*dz);
                            if (elen < 1e-10) continue;
                            dx /= elen; dy /= elen; dz /= elen;
                            double dot = Math.Abs(dx*ex + dy*ey + dz*ez);
                            if (dot > bestDot)
                            {
                                bestDot = dot; bestEdge = edge;
                                bestDx = dx; bestDy = dy; bestDz = dz;
                                bestMx = (sp[0] + ep2[0]) / 2;
                                bestMy = (sp[1] + ep2[1]) / 2;
                                bestMz = (sp[2] + ep2[2]) / 2;
                            }
                        }
                    }
                    if (bestEdge == null) return false;
                    actualDx = bestDx; actualDy = bestDy; actualDz = bestDz;

                    var extR = (ModelDocExtension)doc.Extension;
                    double rayOffset = 0.002;
                    bool hit = false;
                    double[,] rayDirs = new double[,] {
                        { 0, 0, -1 }, { 0, 0,  1 },
                        {-1, 0,  0 }, { 1, 0,  0 },
                        { 0,-1,  0 }, { 0, 1,  0 }
                    };
                    for (int ri = 0; ri < 6 && !hit; ri++)
                    {
                        double rdx = rayDirs[ri, 0];
                        double rdy = rayDirs[ri, 1];
                        double rdz = rayDirs[ri, 2];
                        hit = extR.SelectByRay(
                            bestMx - rdx * rayOffset,
                            bestMy - rdy * rayOffset,
                            bestMz - rdz * rayOffset,
                            rdx, rdy, rdz,
                            rayOffset * 0.5,
                            (int)swSelectType_e.swSelEDGES,
                            true, mark, 0);
                    }
                    if (!hit)
                    {
                        var sm2 = (SelectionMgr)doc.SelectionManager;
                        var sd = sm2.CreateSelectData();
                        sd.Mark = mark;
                        hit = ((dynamic)bestEdge).Select4(true, sd);
                    }
                    return hit;
                }

                var ext2lp = (ModelDocExtension)doc.Extension;

                doc.ClearSelection2(true);
                string firstFeature = featureNames.Length > 0 ? featureNames[0] : featureName;
                if (!string.IsNullOrWhiteSpace(firstFeature))
                {
                    ext2lp.SelectByID2(firstFeature, "BODYFEATURE", 0, 0, 0, false, 0, null, 0);
                    doc.ActivateSelectedFeature();
                    doc.ClearSelection2(true);
                }

                bool dir1Selected = SelectEdgeAlongVector(signedTx1, signedTy1, signedTz1, 1,
                    out double actualDx1, out double actualDy1, out double actualDz1);
                if (!dir1Selected)
                    throw new Exception($"linearPattern: no edge found along direction ({signedTx1:F2}, {signedTy1:F2}, {signedTz1:F2})");

                double dotSign1 = signedTx1*actualDx1 + signedTy1*actualDy1 + signedTz1*actualDz1;
                bool finalReverse1 = dotSign1 < 0;

                bool finalReverse2 = false;
                if (hasDir2)
                {
                    bool dir2Selected = SelectEdgeAlongVector(signedTx2, signedTy2, signedTz2, 2,
                        out double actualDx2, out double actualDy2, out double actualDz2);
                    if (!dir2Selected)
                        throw new Exception($"linearPattern: no edge found along direction ({signedTx2:F2}, {signedTy2:F2}, {signedTz2:F2})");

                    double dotSign2 = signedTx2*actualDx2 + signedTy2*actualDy2 + signedTz2*actualDz2;
                    finalReverse2 = dotSign2 < 0;
                }

                if (featureNames.Length > 0)
                {
                    foreach (var fn in featureNames)
                        ext2lp.SelectByID2(fn, "BODYFEATURE", 0, 0, 0, true, 4, null, 0);
                }
                else if (!string.IsNullOrWhiteSpace(featureName))
                {
                    ext2lp.SelectByID2(featureName, "BODYFEATURE", 0, 0, 0, true, 4, null, 0);
                }

                var fm = (FeatureManager)doc.FeatureManager;
                var featData = (ILinearPatternFeatureData)fm.CreateDefinition((int)swFeatureNameID_e.swFmLPattern);
                featData.D1EndCondition = 0;
                featData.D1ReverseDirection = finalReverse1;
                featData.D1Spacing = spacing1;
                featData.D1TotalInstances = count1;
                featData.D2EndCondition = 0;
                featData.D2PatternSeedOnly = false;
                featData.D2ReverseDirection = finalReverse2;
                featData.D2Spacing = hasDir2 ? spacing2 : spacing1;
                featData.D2TotalInstances = hasDir2 ? count2 : 1;
                featData.GeometryPattern = false;
                featData.VarySketch = false;

                // Handle skip instances
                if (input.TryGetProperty("skipInstances", out var skipEl) && skipEl.ValueKind == JsonValueKind.Array)
                {
                    var skipList = new List<object>();
                    foreach (var item in skipEl.EnumerateArray())
                        if (item.ValueKind == JsonValueKind.Number)
                            skipList.Add(item.GetInt32());
                    if (skipList.Count > 0)
                        featData.SkippedItemArray = skipList.ToArray();
                }

                var feat = fm.CreateFeature(featData);
                if (feat == null) throw new Exception("Linear pattern failed — check feature name and direction");
                var allNames = featureNames.Length > 0 ? featureNames : new[] { featureName };
                return new { created = feat.Name, type = "linearPattern", featureCount = allNames.Length };
            }
            
            case "circularPattern":
            {
                var doc = RequireActiveModel();
                ExitSketchIfOpen(doc);
                var featureName  = GetString(input, "featureName", "");
                var featureNames = GetStringArray(input, "featureNames");
                var axisStr      = GetString(input, "axis", "").ToUpperInvariant();
                var count        = GetInt(input, "count", 4);
                var angle        = GetDouble(input, "angle", 360) * Math.PI / 180.0;

                // Resolve axis direction vector
                double ax, ay, az;
                if (!string.IsNullOrWhiteSpace(axisStr))
                {
                    ax = axisStr == "X" ? 1 : 0;
                    ay = axisStr == "Y" ? 1 : 0;
                    az = axisStr == "Z" ? 1 : 0;
                }
                else
                {
                    ax = GetDouble(input, "axisX", 0);
                    ay = GetDouble(input, "axisY", 0);
                    az = GetDouble(input, "axisZ", 1);
                }
                double alen = Math.Sqrt(ax*ax + ay*ay + az*az);
                if (alen < 1e-10) throw new Exception("circularPattern: axis vector is zero length");
                ax /= alen; ay /= alen; az /= alen;

                var ext2cp = (ModelDocExtension)doc.Extension;
                var fm = (FeatureManager)doc.FeatureManager;

                // Step 1: activate feature context
                doc.ClearSelection2(true);
                string firstFeature = featureNames.Length > 0 ? featureNames[0] : featureName;
                if (!string.IsNullOrWhiteSpace(firstFeature))
                {
                    ext2cp.SelectByID2(firstFeature, "BODYFEATURE", 0, 0, 0, false, 0, null, 0);
                    doc.ActivateSelectedFeature();
                    doc.ClearSelection2(true);
                }

                // Step 2: create a 3D sketch line through the origin along the axis direction
                double linLen = 0.1;
                var skMgr = (SketchManager)doc.SketchManager;
                skMgr.Insert3DSketch(true);
                var skLine = skMgr.CreateLine(
                    -ax * linLen, -ay * linLen, -az * linLen,
                    ax * linLen,  ay * linLen,  az * linLen);
                skMgr.Insert3DSketch(true); // exit sketch

                if (skLine == null)
                    throw new Exception("circularPattern: failed to create 3D sketch line for reference axis");

                // Find the 3D sketch name by walking feature tree for last 3DProfileFeature
                string sketchName = "";
                var featIter = doc.FirstFeature() as Feature;
                while (featIter != null)
                {
                    if (featIter.GetTypeName2() == "3DProfileFeature")
                        sketchName = featIter.Name;
                    featIter = featIter.GetNextFeature() as Feature;
                }
                if (string.IsNullOrWhiteSpace(sketchName))
                    throw new Exception("circularPattern: failed to find 3D sketch for reference axis");

                // Step 3: select the sketch line and create the reference axis
                doc.ClearSelection2(true);
                string lineId = $"Line1@{sketchName}";
                bool lineSelected = ext2cp.SelectByID2(lineId, "EXTSKETCHSEGMENT", 0, 0, 0, false, 0, null, 0);
                if (!lineSelected)
                    throw new Exception($"circularPattern: could not select sketch line '{lineId}'");

                // Collect existing axis names before insert
                var axisNamesBefore = new HashSet<string>();
                var featScan = doc.FirstFeature() as Feature;
                while (featScan != null)
                {
                    if (featScan.GetTypeName2() == "RefAxis")
                        axisNamesBefore.Add(featScan.Name);
                    featScan = featScan.GetNextFeature() as Feature;
                }

                bool axisInserted = doc.InsertAxis2(true);
                if (!axisInserted)
                    throw new Exception("circularPattern: InsertAxis2 failed");

                // Find the newly created axis
                string refAxisName = "";
                Feature refAxisFeat = null;
                featScan = doc.FirstFeature() as Feature;
                while (featScan != null)
                {
                    if (featScan.GetTypeName2() == "RefAxis" && !axisNamesBefore.Contains(featScan.Name))
                    {
                        refAxisName = featScan.Name;
                        refAxisFeat = featScan;
                        break;
                    }
                    featScan = featScan.GetNextFeature() as Feature;
                }
                if (string.IsNullOrWhiteSpace(refAxisName))
                    throw new Exception("circularPattern: failed to find newly created reference axis");

                // Step 4: select feature(s) with mark 4, then axis with mark 1
                doc.ClearSelection2(true);
                if (featureNames.Length > 0)
                {
                    foreach (var fn in featureNames)
                        ext2cp.SelectByID2(fn, "BODYFEATURE", 0, 0, 0, true, 4, null, 0);
                }
                else if (!string.IsNullOrWhiteSpace(featureName))
                {
                    ext2cp.SelectByID2(featureName, "BODYFEATURE", 0, 0, 0, false, 4, null, 0);
                }
                bool axisSelected = ext2cp.SelectByID2(refAxisName, "AXIS", 0, 0, 0, true, 1, null, 0);
                if (!axisSelected)
                    throw new Exception($"circularPattern: could not select reference axis '{refAxisName}'");

                // Step 5: create the circular pattern
                var featData = (ICircularPatternFeatureData)fm.CreateDefinition((int)swFeatureNameID_e.swFmCirPattern);
                featData.EqualSpacing = true;
                featData.GeometryPattern = false;
                featData.ReverseDirection = false;
                featData.Spacing = angle;
                featData.TotalInstances = count;
                featData.VarySketch = false;
                var feat = fm.CreateFeature(featData);
                if (feat == null) throw new Exception("Circular pattern failed — check feature name and axis");

                // Step 6: hide the temporary 3D sketch and reference axis
                doc.ClearSelection2(true);
                // Hide the sketch
                var sketchFeat = FindFeatureByName(doc, sketchName);
                if (sketchFeat != null)
                {
                    ext2cp.SelectByID2(sketchName, "SKETCH", 0, 0, 0, false, 0, null, 0);
                    doc.BlankSketch();
                    doc.ClearSelection2(true);
                }
                // Hide the axis
                if (refAxisFeat != null)
                {
                    ext2cp.SelectByID2(refAxisName, "AXIS", 0, 0, 0, false, 0, null, 0);
                    doc.BlankRefGeom();
                    doc.ClearSelection2(true);
                }

                var allNames = featureNames.Length > 0 ? featureNames : new[] { featureName };
                return new { created = feat.Name, type = "circularPattern", count, featureCount = allNames.Length, axis = refAxisName };
            }

            case "mirrorFeature":
            {
                var doc = RequireActiveModel();
                ExitSketchIfOpen(doc);
                var featureName  = GetString(input, "featureName", "");
                var featureNames = GetStringArray(input, "featureNames");
                var mirrorPlane  = GetString(input, "mirrorPlane",
                                GetString(input, "mirrorplane", ""));
                if (string.IsNullOrWhiteSpace(mirrorPlane))
                    throw new Exception("mirrorPlane is required");

                doc.ClearSelection2(true);
                var ext2mf = (ModelDocExtension)doc.Extension;

                // Select mirror plane
                bool planeSelected = ext2mf.SelectByID2(mirrorPlane, "PLANE", 0, 0, 0, false, 2, null, 0);
                if (!planeSelected)
                {
                    // Try appending " Plane" suffix for standard planes
                    planeSelected = ext2mf.SelectByID2(mirrorPlane + " Plane", "PLANE", 0, 0, 0, false, 2, null, 0);
                }
                if (!planeSelected)
                    throw new Exception($"mirrorFeature: could not select plane '{mirrorPlane}' — use 'Front Plane', 'Top Plane', 'Right Plane', or a named reference plane");

                // Select features
                if (featureNames.Length > 0)
                {
                    foreach (var fn in featureNames)
                        ext2mf.SelectByID2(fn, "BODYFEATURE", 0, 0, 0, true, 1, null, 0);
                }
                else if (!string.IsNullOrWhiteSpace(featureName))
                {
                    ext2mf.SelectByID2(featureName, "BODYFEATURE", 0, 0, 0, true, 1, null, 0);
                }

                var fm = (FeatureManager)doc.FeatureManager;
                var feat = fm.InsertMirrorFeature(false, false, false, false);
                if (feat == null) throw new Exception("Mirror feature failed — check feature name and plane");
                var allNames = featureNames.Length > 0 ? featureNames : new[] { featureName };
                return new { created = feat.Name, type = "mirrorFeature", featureCount = allNames.Length };
            }

            case "curvePattern":
            {
                var doc = RequireActiveModel();
                ExitSketchIfOpen(doc);
                var featureName  = GetString(input, "featureName", "");
                var featureNames = GetStringArray(input, "featureNames");
                var curveName    = GetString(input, "curveName", "");
                var count        = GetInt(input, "count", 4);
                var spacing      = GetDouble(input, "spacing", 0);

                if (string.IsNullOrWhiteSpace(featureName) && featureNames.Length == 0)
                    throw new Exception("featureName or featureNames is required");
                if (string.IsNullOrWhiteSpace(curveName))
                    throw new Exception("curveName is required");

                doc.ClearSelection2(true);
                var ext2cp2 = (ModelDocExtension)doc.Extension;

                // Select curve segment — try multiple name formats matching macro behavior
                // Macro uses "Spline1@SketchName" with type "EXTSKETCHSEGMENT"
                bool curveSelected = false;
                string[] segmentPrefixes = { "Spline1", "Line1", "Arc1", "Spline2", "Line2", "Arc2" };
                foreach (var prefix in segmentPrefixes)
                {
                    string segId = $"{prefix}@{curveName}";
                    curveSelected = ext2cp2.SelectByID2(segId, "EXTSKETCHSEGMENT", 0, 0, 0, false, 1, null, 0);
                    if (curveSelected) break;
                }
                if (!curveSelected)
                {
                    // Fallback: try SelectFirstSegmentInSketch
                    curveSelected = SelectFirstSegmentInSketch(doc, curveName, ext2cp2, 1);
                }
                if (!curveSelected)
                    throw new Exception($"curvePattern: could not select curve in sketch '{curveName}' — ensure the sketch contains a spline, arc, or line");

                // Select features with mark 4
                if (featureNames.Length > 0)
                {
                    foreach (var fn in featureNames)
                        ext2cp2.SelectByID2(fn, "BODYFEATURE", 0, 0, 0, true, 4, null, 0);
                }
                else
                {
                    ext2cp2.SelectByID2(featureName, "BODYFEATURE", 0, 0, 0, true, 4, null, 0);
                }

                var fm = (FeatureManager)doc.FeatureManager;
                bool equalSpacing = spacing <= 0;
                dynamic featData = fm.CreateDefinition((int)swFeatureNameID_e.swFmCurvePattern);
                featData.D1AlignmentMethod = 1;
                featData.D1CurveMethod = 0;
                featData.D1InstanceCount = count;
                featData.D1IsEqualSpaced = equalSpacing;
                featData.D1ReverseDirection = false;
                featData.D1Spacing = equalSpacing ? 0.01 : spacing;
                featData.D2InstanceCount = 1;
                featData.D2IsEqualSpaced = false;
                featData.D2PatternSeedOnly = false;
                featData.D2ReverseDirection = false;
                featData.D2Spacing = 0.00254;
                featData.Dir2Specified = false;
                var feat = fm.CreateFeature(featData);
                if (feat == null) throw new Exception("curvePattern failed — ensure a curve/edge and a feature are selected");
                var allNames = featureNames.Length > 0 ? featureNames : new[] { featureName };
                return new { created = feat.Name, type = "curvePattern", featureCount = allNames.Length, curveName, count };
            }

            // ── Feature Tree ──────────────────────────────────────────────────

            case "getFeatureTree":
            {
                var doc = RequireActiveModel();
                var list = new List<object>();
                Feature f;
                if (doc.GetType() == (int)swDocumentTypes_e.swDocPART)
                    f = (Feature)((PartDoc)doc).FirstFeature();
                else
                    f = (Feature)doc.FirstFeature();
                while (f != null)
                {
                    var rawType = f.GetTypeName2() ?? "";
                    var simpleType = ClassifyFeatureType(rawType, f.Name);
                    list.Add(new
                    {
                        name = f.Name,
                        type = simpleType,
                        typeName = rawType,
                        suppressed = f.IsSuppressed()
                    });
                    f = (Feature)f.GetNextFeature();
                }
                return new { features = list, count = list.Count };
            }

            case "getFeatureByName":
            {
                var doc = RequireActiveModel();
                var nm = GetString(input, "featureName", "");
                if (string.IsNullOrWhiteSpace(nm)) throw new Exception("featureName is required");
                var feat = FindFeatureByName(doc, nm);
                if (feat == null) return new { found = false, name = nm, featureName = nm };
                var rawType2 = feat.GetTypeName2() ?? "";
                return new
                {
                    found = true,
                    name = nm,
                    featureName = nm,
                    type = ClassifyFeatureType(rawType2, nm),
                    typeName = rawType2,
                    suppressed = feat.IsSuppressed()
                };
            }

            case "deleteFeature":
            {
                var doc = RequireActiveModel();
                var nm = GetString(input, "featureName", "");
                if (string.IsNullOrWhiteSpace(nm)) throw new Exception("featureName is required");
                doc.ClearSelection2(true);
                // Try multiple type strings
                if (!SelectById(doc, nm, "BODYFEATURE", false) &&
                    !SelectById(doc, nm, "SKETCH", false) &&
                    !SelectById(doc, nm, "REFPLANE", false) &&
                    !SelectById(doc, nm, "REFCURVE", false))
                    throw new Exception("Could not select feature for delete: " + nm);
                doc.Extension.DeleteSelection2((int)swDeleteSelectionOptions_e.swDelete_Absorbed);
                return new { deleted = nm };
            }

            case "suppressFeature":
            {
                var doc = RequireActiveModel();
                var nm = GetString(input, "featureName", "");
                var feat = FindFeatureByName(doc, nm);
                if (feat == null) throw new Exception("Feature not found: " + nm);
                feat.SetSuppression2((int)swFeatureSuppressionAction_e.swSuppressFeature, (int)swInConfigurationOpts_e.swThisConfiguration, null);
                doc.ForceRebuild3(false);
                return new { suppressed = nm };
            }

            case "unsuppressFeature":
            {
                var doc = RequireActiveModel();
                var nm = GetString(input, "featureName", "");
                var feat = FindFeatureByName(doc, nm);
                if (feat == null) throw new Exception("Feature not found: " + nm);
                feat.SetSuppression2((int)swFeatureSuppressionAction_e.swUnSuppressFeature, (int)swInConfigurationOpts_e.swThisConfiguration, null);
                doc.ForceRebuild3(false);
                return new { unsuppressed = nm };
            }

            case "renameFeature":
            {
                var doc = RequireActiveModel();
                var oldName = GetString(input, "oldName", "");
                var newName = GetString(input, "newName", "");
                var feat = FindFeatureByName(doc, oldName);
                if (feat == null) throw new Exception("Feature not found: " + oldName);
                feat.Name = newName;
                return new { renamed = true, oldName, newName };
            }

            case "reorderFeature":
            {
                var doc = RequireActiveModel();
                var featureName = GetString(input, "featureName", "");
                var moveAfter  = GetString(input, "moveAfter",  "");
                var moveBefore = GetString(input, "moveBefore", "");
                if (string.IsNullOrWhiteSpace(featureName)) throw new Exception("featureName is required");
                bool ok;
                if (!string.IsNullOrWhiteSpace(moveBefore))
                {
                    ok = doc.Extension.ReorderFeature(featureName, moveBefore,
                        (int)swMoveLocation_e.swMoveBefore);
                    return new { reordered = ok, featureName, movedBefore = moveBefore };
                }
                if (string.IsNullOrWhiteSpace(moveAfter)) throw new Exception("moveAfter or moveBefore is required");
                ok = doc.Extension.ReorderFeature(featureName, moveAfter,
                    (int)swMoveLocation_e.swMoveAfter);
                return new { reordered = ok, featureName, movedAfter = moveAfter };
            }

            case "rollbackTo":
            {
                var doc = RequireActiveModel();
                var featureName = GetString(input, "featureName", "");
                if (string.IsNullOrWhiteSpace(featureName)) throw new Exception("featureName is required");
                doc.ClearSelection2(true);
                SelectById(doc, featureName, "BODYFEATURE", false);
                var ok = doc.FeatureManager.EditRollback(
                    (int)swMoveRollbackBarTo_e.swMoveRollbackBarToBeforeFeature, featureName);
                return new { rolledBack = ok, featureName };
            }

            case "createFolder":
            {
                var doc = RequireActiveModel();
                var folderName = GetString(input, "folderName", "");
                var afterFeature = GetString(input, "afterFeature", "");
                if (string.IsNullOrWhiteSpace(folderName)) throw new Exception("folderName is required");
                if (string.IsNullOrWhiteSpace(afterFeature)) throw new Exception("afterFeature is required — specify the feature the folder should appear before in the tree");

                doc.ClearSelection2(true);
                var ext = (ModelDocExtension)doc.Extension;
                bool ok = ext.SelectByID2(afterFeature, "BODYFEATURE", 0, 0, 0, false, 0, null, 0);
                if (!ok) throw new Exception($"createFolder: could not find feature '{afterFeature}'");

                var fm = (FeatureManager)doc.FeatureManager;
                var folder = fm.InsertFeatureTreeFolder2((int)swFeatureTreeFolderType_e.swFeatureTreeFolder_EmptyBefore);
                if (folder == null) throw new Exception("createFolder: failed to create folder");

                bool renamed = doc.SelectedFeatureProperties(0, 0, 0, 0, 0, 0, 0, true, false, folderName);
                if (!renamed) throw new Exception($"createFolder: folder created but could not be renamed to '{folderName}'");

                doc.ClearSelection2(true);
                return new { created = folderName };
            }

            case "moveFeatureToFolder":
            {
                var doc = RequireActiveModel();
                var featureName = GetString(input, "featureName", "");
                var folderName = GetString(input, "folderName", "");
                if (string.IsNullOrWhiteSpace(featureName)) throw new Exception("featureName is required");
                if (string.IsNullOrWhiteSpace(folderName)) throw new Exception("folderName is required");

                var part = doc as PartDoc;
                if (part == null) throw new Exception("moveFeatureToFolder: requires an active part document");

                doc.ClearSelection2(true);
                var ext = (ModelDocExtension)doc.Extension;
                bool selected = ext.SelectByID2(featureName, "BODYFEATURE", 0, 0, 0, false, 0, null, 0);
                if (!selected) throw new Exception($"moveFeatureToFolder: could not find feature '{featureName}'");

                var iPart = (IPartDoc)part;
                bool ok = iPart.ReorderFeature(featureName, folderName);
                if (!ok) throw new Exception($"moveFeatureToFolder: could not move '{featureName}' into folder '{folderName}'");

                doc.ClearSelection2(true);
                return new { moved = true, featureName, folderName };
            }

            case "groupFeaturesInFolder":
            {
                var doc = RequireActiveModel();
                var featureNames = GetStringArray(input, "featureNames");
                var folderName = GetString(input, "folderName", "");
                if (featureNames.Length == 0) throw new Exception("groupFeaturesInFolder: featureNames array is required");
                if (string.IsNullOrWhiteSpace(folderName)) throw new Exception("groupFeaturesInFolder: folderName is required");

                doc.ClearSelection2(true);
                var ext = (ModelDocExtension)doc.Extension;
                for (int i = 0; i < featureNames.Length; i++)
                {
                    bool append = i > 0;
                    bool ok = ext.SelectByID2(featureNames[i], "BODYFEATURE", 0, 0, 0, append, 0, null, 0);
                    if (!ok) throw new Exception($"groupFeaturesInFolder: could not select feature '{featureNames[i]}'");
                }

                var fm = (FeatureManager)doc.FeatureManager;
                var folder = fm.InsertFeatureTreeFolder2((int)swFeatureTreeFolderType_e.swFeatureTreeFolder_Containing);
                if (folder == null) throw new Exception("groupFeaturesInFolder: failed to create folder");

                bool renamed = doc.SelectedFeatureProperties(0, 0, 0, 0, 0, 0, 0, true, false, folderName);
                if (!renamed) throw new Exception($"groupFeaturesInFolder: folder created but could not be renamed to '{folderName}'");

                doc.ClearSelection2(true);
                return new { created = folderName, featureCount = featureNames.Length };
            }

            case "removeFolder":
            {
                var doc = RequireActiveModel();
                var folderName = GetString(input, "folderName", "");
                if (string.IsNullOrWhiteSpace(folderName)) throw new Exception("folderName is required");

                doc.ClearSelection2(true);
                var ext = (ModelDocExtension)doc.Extension;
                bool selected = ext.SelectByID2(folderName, "FTRFOLDER", 0, 0, 0, false, 0, null, 0);
                if (!selected) throw new Exception($"removeFolder: could not find folder '{folderName}'");

                doc.EditDelete();
                doc.ClearSelection2(true);
                return new { removed = folderName };
            }
            case "getSolidBodies":
            {
                var doc = RequireActiveModel();
                var names = new List<string>();
                try
                {
                    PartDoc part = null;
                    if (doc.GetType() == (int)swDocumentTypes_e.swDocPART)
                        part = (PartDoc)doc;
                    if (part != null)
                    {
                        object vBodies = part.GetBodies2((int)swBodyType_e.swAllBodies, true);
                        if (vBodies is object[] arr)
                            foreach (Body2 b in arr)
                                if (b != null) names.Add(b.Name);
                    }
                }
                catch (Exception ex)
                {
                    throw new Exception("GetBodies2 failed: " + ex.Message);
                }
                return new { bodies = names, count = names.Count };
            }

            case "rollbackToEnd":
            {
                var doc = RequireActiveModel();
                // EditRollback with swMoveRollbackBarToEnd moves the bar to the end
                var ok = doc.FeatureManager.EditRollback(
                    (int)swMoveRollbackBarTo_e.swMoveRollbackBarToEnd, "");
                return new { rolledForward = ok };
            }

            case "editFeature":
            {
                var doc = RequireActiveModel();
                var featureName = GetString(input, "featureName", "");
                if (string.IsNullOrWhiteSpace(featureName)) throw new Exception("featureName is required");

                var feat = FindFeatureByName(doc, featureName);
                if (feat == null) throw new Exception("Feature not found: " + featureName);

                // Select the feature and open its property manager for editing
                doc.ClearSelection2(true);
                SelectById(doc, featureName, "BODYFEATURE", false);

                // EditDefinition opens the feature's PM page without any UI dialog
                doc.ClearSelection2(true);
                SelectById(doc, featureName, "BODYFEATURE", false);
                swApp.RunCommand((int)swCommands_e.swCommands_EditFeature, "");
                return new { editing = featureName, opened = true };
            }

            // ── Selection ─────────────────────────────────────────────────────

            case "selectByName":
                {
                    var doc = RequireActiveModel();
                    var nm = GetString(input, "name", "");
                    var tp = GetString(input, "type", "");
                    if (string.IsNullOrWhiteSpace(nm) || string.IsNullOrWhiteSpace(tp))
                        throw new Exception("name and type are required");
                    var typeUpper = tp.ToUpperInvariant();
                    var append = GetBool(input, "append", false);
                    if (!append) doc.ClearSelection2(true);
                    bool ok = SelectById(doc, nm, typeUpper, append);
                    if (!ok && typeUpper == "PLANE" && !nm.EndsWith(" Plane", StringComparison.OrdinalIgnoreCase))
                        ok = SelectById(doc, nm + " Plane", typeUpper, append);
                    return new { selected = ok, name = nm, type = tp };
            }

            case "selectFace":
            {
                var doc = RequireActiveModel();
                var part = doc as PartDoc;
                var featName = GetString(input, "featureName", "");
                var idx = GetInt(input, "faceIndex", 0);
                var bodyIndex = GetInt(input, "bodyIndex", 0);
                var append = GetBool(input, "append", false);
                if (!append) doc.ClearSelection2(true);
                if (part != null)
                {
                    object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
                    if (vBodies is object[] bodies && bodyIndex < bodies.Length)
                    {
                        var body = (Body2)bodies[bodyIndex];
                        object vFaces = body.GetFaces();
                        if (vFaces is object[] faces && idx < faces.Length && faces[idx] is Face2 face)
                        {
                            var selMgr = (SelectionMgr)doc.SelectionManager;
                            ((dynamic)face).Select4(append, selMgr.CreateSelectData());
                            return new { selected = true, featureName = featName, faceIndex = idx, bodyIndex };
                        }
                    }
                }
                return new { selected = false, featureName = featName, faceIndex = idx, bodyIndex };
            }

            case "selectEdge":
            {
                var doc = RequireActiveModel();
                var part = doc as PartDoc;
                var featName = GetString(input, "featureName", "");
                var idx = GetInt(input, "edgeIndex", 0);
                var append = GetBool(input, "append", false);
                if (!append) doc.ClearSelection2(true);
                bool ok = false;
                if (!string.IsNullOrWhiteSpace(featName))
                {
                    var feat = FindFeatureByName(doc, featName);
                    if (feat != null)
                    {
                        var seen = new HashSet<int>();
                        var featEdges = new List<Edge>();
                        object vFacesF = feat.GetFaces();
                        if (vFacesF is object[] facesF)
                        {
                            foreach (var fo in facesF)
                            {
                                if (!(fo is Face2 ff)) continue;
                                object vEd = ff.GetEdges();
                                if (!(vEd is object[] eds)) continue;
                                foreach (var eo in eds)
                                {
                                    if (!(eo is Edge fe)) continue;
                                    int eid = System.Runtime.InteropServices.Marshal.GetIUnknownForObject(fe).GetHashCode();
                                    if (seen.Add(eid)) featEdges.Add(fe);
                                }
                            }
                        }
                        if (idx < featEdges.Count)
                        {
                            var sm2 = (SelectionMgr)doc.SelectionManager;
                            var sd = sm2.CreateSelectData();
                            ok = ((dynamic)featEdges[idx]).Select4(append, sd);
                        }
                    }
                }
                if (!ok && part != null)
                {
                    object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
                    if (vBodies is object[] bodies)
                    {
                        foreach (Body2 body in bodies)
                        {
                            if (body == null) continue;
                            object vEdges = body.GetEdges();
                            if (!(vEdges is object[] edges)) continue;
                            if (idx < edges.Length && edges[idx] is Edge targetEdge)
                            {
                                var sm2 = (SelectionMgr)doc.SelectionManager;
                                var sd = sm2.CreateSelectData();
                                ok = ((dynamic)targetEdge).Select4(append, sd);
                                break;
                            }
                        }
                    }
                }
                return new { selected = ok, featureName = featName, edgeIndex = idx };
            }

            case "selectAll":
            {
                var doc = RequireActiveModel();
                ((ModelDocExtension)doc.Extension).SelectAll();
                return new { selected = true };
                }

            case "getSelectedObjects":
            {
                var doc = RequireActiveModel();
                var sm = (SelectionMgr)doc.SelectionManager;
                var n = sm.GetSelectedObjectCount2((int)swSelectOption_e.swSelectOptionDefault);
                var items = new List<object>();
                for (var i = 1; i <= n; i++)
                {
                    var t = sm.GetSelectedObjectType3(i, -1);
                    var selObj = GetSelectedObjectSafe(sm, i);
                    var displayName = ResolveSelectedEntityDisplayName(doc, selObj, t);
                    var persistB64 = TryGetPersistReferenceBase64(doc, selObj);
                    items.Add(new
                    {
                        index = i,
                        type = t,
                        name = displayName,
                        persistentReferenceId = persistB64
                    });
                }
                return new { count = n, items };
            }

            case "getFaces":
            {
                var part = RequirePartDoc();
                var doc = (ModelDoc2)part;
                var bodyIndex = GetInt(input, "bodyIndex", 0);
                object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
                if (!(vBodies is object[] bodies) || bodies.Length == 0)
                    throw new Exception("No solid bodies found");
                if (bodyIndex < 0 || bodyIndex >= bodies.Length)
                    throw new Exception($"bodyIndex {bodyIndex} out of range — part has {bodies.Length} solid bodies");
                var body = (Body2)bodies[bodyIndex];
                object vFaces = body.GetFaces();
                var faceList = new List<object>();
                if (vFaces is object[] faces)
                {
                    // First pass — collect all face data
                    var faceData = new List<(int index, double nx, double ny, double nz, double area, double cx, double cy, double cz, string featureName)>();
                    for (int fi = 0; fi < faces.Length; fi++)
                    {
                        if (!(faces[fi] is Face2 face)) continue;
                        var normal = (double[])face.Normal;
                        var area = face.GetArea();
                        var featureName = TryResolveOwningFeatureNameForFace(doc, face);
                        double[] box = face.GetBox() as double[];
                        double fcx = box != null && box.Length >= 6 ? (box[0] + box[3]) / 2 : 0;
                        double fcy = box != null && box.Length >= 6 ? (box[1] + box[4]) / 2 : 0;
                        double fcz = box != null && box.Length >= 6 ? (box[2] + box[5]) / 2 : 0;
                        double nx = normal != null && normal.Length > 0 ? normal[0] : 0.0;
                        double ny = normal != null && normal.Length > 1 ? normal[1] : 0.0;
                        double nz = normal != null && normal.Length > 2 ? normal[2] : 0.0;
                        faceData.Add((fi, nx, ny, nz, area, fcx, fcy, fcz, featureName));
                    }

                    // Find highest/lowest Z centroids and largest area
                    double maxCz = 0, minCz = 0, maxArea = 0;
                    if (faceData.Count > 0)
                    {
                        maxCz = faceData[0].cz;
                        minCz = faceData[0].cz;
                        maxArea = faceData[0].area;
                        foreach (var fd in faceData)
                        {
                            if (fd.cz > maxCz) maxCz = fd.cz;
                            if (fd.cz < minCz) minCz = fd.cz;
                            if (fd.area > maxArea) maxArea = fd.area;
                        }
                    }

                    // Second pass — build output with derived fields
                    foreach (var f in faceData)
                    {
                        bool isHighestZ = Math.Abs(f.cz - maxCz) < 1e-6;
                        bool isLowestZ  = Math.Abs(f.cz - minCz) < 1e-6;
                        bool isLargest  = Math.Abs(f.area - maxArea) < 1e-10;

                        faceList.Add(new
                        {
                            index       = f.index,
                            normalX     = f.nx,
                            normalY     = f.ny,
                            normalZ     = f.nz,
                            area        = f.area,
                            areaMm2     = Math.Round(f.area * 1e6, 2),
                            cx          = f.cx,
                            cy          = f.cy,
                            cz          = f.cz,
                            isHighestZ,
                            isLowestZ,
                            isLargest,
                            featureName = f.featureName
                        });
                    }
                }
                return new { bodyIndex, faceCount = faceList.Count, faces = faceList };
            }
            case "getEdges":
            {
                var part = RequirePartDoc();
                var doc = (ModelDoc2)part;
                doc.ForceRebuild3(false);
                var bodyIndex = GetInt(input, "bodyIndex", 0);
                var filterFeat = GetString(input, "featureName", "");
                object vBodiesE = part.GetBodies2((int)swBodyType_e.swSolidBody, false);
                if (!(vBodiesE is object[] bodiesE) || bodiesE.Length == 0)
                    throw new Exception("No solid bodies found");
                if (bodyIndex < 0 || bodyIndex >= bodiesE.Length)
                    throw new Exception($"bodyIndex {bodyIndex} out of range — part has {bodiesE.Length} solid bodies");
                var bodyE = (Body2)bodiesE[bodyIndex];
                var edgeList = new List<object>();
                IEnumerable<Edge> edgeSource;
                if (!string.IsNullOrWhiteSpace(filterFeat))
                {
                    var feat = FindFeatureByName(doc, filterFeat);
                    var featEdges = new List<Edge>();
                    if (feat != null)
                    {
                        var seen = new HashSet<int>();
                        object vFacesF = feat.GetFaces();
                        if (vFacesF is object[] facesF)
                        {
                            foreach (var fo in facesF)
                            {
                                if (!(fo is Face2 ff)) continue;
                                object vEd = ff.GetEdges();
                                if (!(vEd is object[] eds)) continue;
                                foreach (var eo in eds)
                                {
                                    if (!(eo is Edge fe)) continue;
                                    int eid = System.Runtime.InteropServices.Marshal.GetIUnknownForObject(fe).GetHashCode();
                                    if (seen.Add(eid)) featEdges.Add(fe);
                                }
                            }
                        }
                    }
                    edgeSource = featEdges;
                }
                else
                {
                    object vEdgesE = bodyE.GetEdges();
                    var allEdges = new List<Edge>();
                    if (vEdgesE is object[] edgesE)
                    {
                        foreach (var eo in edgesE)
                        {
                            if (eo is Edge e) allEdges.Add(e);
                        }
                    }
                    edgeSource = allEdges;
                }
                int ei2 = 0;
                foreach (var edge in edgeSource)
                {
                    var curve = edge.GetCurve() as Curve;
                    string edgeType = "line";
                    if (curve != null)
                    {
                        if (curve.IsCircle()) edgeType = "circle";
                        else if (curve.IsLine()) edgeType = "line";
                        else edgeType = "arc";
                    }
                    double length = 0;
                    try
                    {
                        if (curve != null)
                        {
                            curve.GetEndParams(out double tStart, out double tEnd, out bool _, out bool __);
                            double tLen = tEnd - tStart;
                            if (edgeType == "circle")
                            {
                                double[] circParams = curve.CircleParams as double[];
                                if (circParams != null && circParams.Length >= 7)
                                {
                                    double radius = circParams[6];
                                    length = Math.Abs(tLen) * radius;
                                }
                            }
                            else
                            {
                                length = Math.Abs(tLen);
                            }
                        }
                    }
                    catch { }
                    double mx = 0, my = 0, mz = 0;
                    try
                    {
                        if (curve != null)
                        {
                            curve.GetEndParams(out double tStart, out double tEnd, out bool _, out bool __);
                            double tMid = (tStart + tEnd) / 2.0;
                            double[] pt = curve.Evaluate2(tMid, 1) as double[];
                            if (pt != null && pt.Length >= 3)
                            {
                                mx = pt[0]; my = pt[1]; mz = pt[2];
                            }
                        }
                        if (mx == 0 && my == 0 && mz == 0)
                        {
                            double[] ep = (double[])((dynamic)edge).GetTessellation(null);
                            if (ep != null && ep.Length >= 6)
                            {
                                mx = (ep[0] + ep[ep.Length - 3]) / 2.0;
                                my = (ep[1] + ep[ep.Length - 2]) / 2.0;
                                mz = (ep[2] + ep[ep.Length - 1]) / 2.0;
                            }
                        }
                    }
                    catch { }
                    string featNameOut = null;
                    try
                    {
                        object twoFaces = edge.GetTwoAdjacentFaces2();
                        if (twoFaces is object[] faceArr && faceArr.Length > 0)
                        {
                            var firstFace = faceArr[0] as Face2;
                            if (firstFace != null)
                            {
                                var feat2 = firstFace.GetFeature() as Feature;
                                if (feat2 != null && !string.IsNullOrWhiteSpace(feat2.Name))
                                    featNameOut = feat2.Name;
                            }
                        }
                    }
                    catch { }
                    edgeList.Add(new
                    {
                        index = ei2++,
                        type = edgeType,
                        length,
                        midX = mx,
                        midY = my,
                        midZ = mz,
                        featureName = featNameOut
                    });
                }
                return new { bodyIndex, edgeCount = edgeList.Count, edges = edgeList };
            }

            case "selectFaceByNormal":
            {
                var part = RequirePartDoc();
                var doc = (ModelDoc2)part;
                var nx = GetDouble(input, "normalX", 0);
                var ny = GetDouble(input, "normalY", 0);
                var nz = GetDouble(input, "normalZ", 1);
                var ox = GetDouble(input, "originX", 0);
                var oy = GetDouble(input, "originY", 0);
                var oz = GetDouble(input, "originZ", 0);
                var append = GetBool(input, "append", false);
                if (!append) doc.ClearSelection2(true);
                double rayLen = 10.0;
                double rayX = ox + nx * rayLen;
                double rayY = oy + ny * rayLen;
                double rayZ = oz + nz * rayLen;
                double dirX = -nx, dirY = -ny, dirZ = -nz;
                int mark = 0;
                var ext = (ModelDocExtension)doc.Extension;
                bool hit = ext.SelectByRay(rayX, rayY, rayZ, dirX, dirY, dirZ,
                    0.001,
                    (int)swSelectType_e.swSelFACES,
                    append,
                    mark,
                    0);
                if (!hit)
                {
                    object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
                    if (vBodies is object[] bodies && bodies.Length > 0)
                    {
                        Face2 bestFace = null;
                        double bestDot = -2;
                        foreach (Body2 body in bodies)
                        {
                            if (body == null) continue;
                            object vF = body.GetFaces();
                            if (!(vF is object[] fArr)) continue;
                            foreach (var fo in fArr)
                            {
                                if (!(fo is Face2 ff)) continue;
                                var n = (double[])ff.Normal;
                                if (n == null || n.Length < 3) continue;
                                double dot = n[0]*nx + n[1]*ny + n[2]*nz;
                                if (dot > bestDot) { bestDot = dot; bestFace = ff; }
                            }
                        }
                        if (bestFace != null && bestDot > 0.99)
                        {
                            var sm2 = (SelectionMgr)doc.SelectionManager;
                            var sd = sm2.CreateSelectData();
                            hit = ((dynamic)bestFace).Select4(append, sd);
                        }
                    }
                }
                if (!hit) throw new Exception("selectFaceByNormal: no face found matching the given normal direction");
                var sm = (SelectionMgr)doc.SelectionManager;
                var selObj = GetSelectedObjectSafe(sm, 1);
                var featName = selObj is Face2 f2 ? TryResolveOwningFeatureNameForFace(doc, f2) : null;
                return new { selected = true, normalX = nx, normalY = ny, normalZ = nz, featureName = featName };
            }

            case "selectFacesByNormal":
            {
                var part = RequirePartDoc();
                var doc = (ModelDoc2)part;
                var nx = GetDouble(input, "normalX", 0);
                var ny = GetDouble(input, "normalY", 0);
                var nz = GetDouble(input, "normalZ", 1);
                var tol = GetDouble(input, "tolerance", 0.01);
                object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
                if (!(vBodies is object[] bodies) || bodies.Length == 0)
                    throw new Exception("No solid bodies found");
                doc.ClearSelection2(true);
                int count = 0;
                var sm = (SelectionMgr)doc.SelectionManager;
                var sd = sm.CreateSelectData();
                foreach (Body2 body in bodies)
                {
                    if (body == null) continue;
                    object vF = body.GetFaces();
                    if (!(vF is object[] fArr)) continue;
                    foreach (var fo in fArr)
                    {
                        if (!(fo is Face2 ff)) continue;
                        var n = (double[])ff.Normal;
                        if (n == null || n.Length < 3) continue;
                        double dot = n[0]*nx + n[1]*ny + n[2]*nz;
                        if (dot >= 1.0 - tol)
                        {
                            try
                            {
                                bool ok = ((dynamic)ff).Select4(true, sd);
                                if (ok) count++;
                            }
                            catch { }
                        }
                    }
                }
                return new { selected = count > 0, faceCount = count, normalX = nx, normalY = ny, normalZ = nz };
            }

            case "getComponents":
            {
                var doc = RequireActiveModel();
                if (doc.GetType() != (int)swDocumentTypes_e.swDocASSEMBLY)
                    throw new Exception("getComponents requires an assembly document");
                var asm3 = (AssemblyDoc)doc;
                object vComps3 = asm3.GetComponents(false);
                var compList = new List<object>();
                if (vComps3 is object[] comps3)
                {
                    foreach (var c in comps3)
                    {
                        if (!(c is Component2 comp3)) continue;
                        string n3;
                        try { n3 = comp3.Name2; } catch { n3 = comp3.Name; }
                        compList.Add(new { name = n3 });
                    }
                }
                return new { count = compList.Count, components = compList };
            }

            case "getComponentFaces":
            {
                var doc = RequireActiveModel();
                if (doc.GetType() != (int)swDocumentTypes_e.swDocASSEMBLY)
                    throw new Exception("getComponentFaces requires an assembly document");
                var compName = GetString(input, "componentName", "");
                if (string.IsNullOrWhiteSpace(compName)) throw new Exception("componentName is required");
                var asm = (AssemblyDoc)doc;
                object vComps = asm.GetComponents(false);
                if (!(vComps is object[] comps)) throw new Exception("No components found in assembly");
                Component2 target = null;
                foreach (var c in comps)
                {
                    if (!(c is Component2 comp)) continue;
                    string n;
                    try { n = comp.Name2; } catch { n = comp.Name; }
                    if (string.Equals(n, compName, StringComparison.OrdinalIgnoreCase))
                    { target = comp; break; }
                }
                if (target == null) throw new Exception($"Component '{compName}' not found");
                object vBodies = target.GetBodies3((int)swBodyType_e.swSolidBody, out _);
                var faceList = new List<object>();
                if (vBodies is object[] bodies2)
                {
                    int fi = 0;
                    foreach (Body2 body in bodies2)
                    {
                        if (body == null) continue;
                        object vF = body.GetFaces();
                        if (!(vF is object[] fArr)) continue;
                        foreach (var fo in fArr)
                        {
                            if (!(fo is Face2 face)) continue;
                            var normal = (double[])face.Normal;
                            double[] box = face.GetBox() as double[];
                            double fcx = box != null && box.Length >= 6 ? (box[0] + box[3]) / 2 : 0;
                            double fcy = box != null && box.Length >= 6 ? (box[1] + box[4]) / 2 : 0;
                            double fcz = box != null && box.Length >= 6 ? (box[2] + box[5]) / 2 : 0;
                            faceList.Add(new
                            {
                                index = fi++,
                                normalX = normal != null && normal.Length > 0 ? normal[0] : 0.0,
                                normalY = normal != null && normal.Length > 1 ? normal[1] : 0.0,
                                normalZ = normal != null && normal.Length > 2 ? normal[2] : 0.0,
                                area = face.GetArea(),
                                cx = fcx,
                                cy = fcy,
                                cz = fcz
                            });
                        }
                    }
                }
                return new { componentName = compName, faceCount = faceList.Count, faces = faceList };
            }

            case "selectComponentFace":
            {
                var doc = RequireActiveModel();
                if (doc.GetType() != (int)swDocumentTypes_e.swDocASSEMBLY)
                    throw new Exception("selectComponentFace requires an assembly document");
                var compName = GetString(input, "componentName", "");
                var faceIndex = GetInt(input, "faceIndex", 0);
                var append = GetBool(input, "append", false);
                if (string.IsNullOrWhiteSpace(compName)) throw new Exception("componentName is required");
                var asm = (AssemblyDoc)doc;
                object vComps = asm.GetComponents(false);
                if (!(vComps is object[] comps)) throw new Exception("No components found");
                Component2 target = null;
                foreach (var c in comps)
                {
                    if (!(c is Component2 comp)) continue;
                    string n;
                    try { n = comp.Name2; } catch { n = comp.Name; }
                    if (string.Equals(n, compName, StringComparison.OrdinalIgnoreCase))
                    { target = comp; break; }
                }
                if (target == null) throw new Exception($"Component '{compName}' not found");
                object vBodies = target.GetBodies3((int)swBodyType_e.swSolidBody, out _);
                if (!(vBodies is object[] bodies3)) throw new Exception("No solid bodies on component");
                int fi2 = 0;
                if (!append) doc.ClearSelection2(true);
                var sm = (SelectionMgr)doc.SelectionManager;
                var sd = sm.CreateSelectData();
                foreach (Body2 body in bodies3)
                {
                    if (body == null) continue;
                    object vF = body.GetFaces();
                    if (!(vF is object[] fArr)) continue;
                    foreach (var fo in fArr)
                    {
                        if (!(fo is Face2 face)) continue;
                        if (fi2 == faceIndex)
                        {
                            bool ok = ((dynamic)face).Select4(append, sd);
                            return new { selected = ok, componentName = compName, faceIndex };
                        }
                        fi2++;
                    }
                }
                throw new Exception($"faceIndex {faceIndex} out of range — component has {fi2} faces");
            }

            case "selectEdgeByPoint":
            {
                var doc = RequireActiveModel();
                var tx  = GetDouble(input, "x", 0);
                var ty  = GetDouble(input, "y", 0);
                var tz  = GetDouble(input, "z", 0);
                var tol = GetDouble(input, "tolerance", 0.005);
                var append = GetBool(input, "append", false);
                if (!append) doc.ClearSelection2(true);
                var ext = (ModelDocExtension)doc.Extension;
                bool hit = ext.SelectByRay(
                    tx + tol, ty + tol, tz + tol,
                    -1, -1, -1,
                    tol,
                    (int)swSelectType_e.swSelEDGES,
                    append, 0, 0);
                if (!hit)
                {
                    PartDoc part = null;
                    if (doc.GetType() == (int)swDocumentTypes_e.swDocPART)
                        part = (PartDoc)doc;
                    object vBodies = part != null
                        ? part.GetBodies2((int)swBodyType_e.swSolidBody, true)
                        : null;
                    Edge bestEdge = null;
                    double bestDist = double.MaxValue;
                    if (vBodies is object[] bodies)
                    {
                        foreach (Body2 body in bodies)
                        {
                            if (body == null) continue;
                            object vEdges = body.GetEdges();
                            if (!(vEdges is object[] edges)) continue;
                            foreach (var eo in edges)
                            {
                                if (!(eo is Edge edge)) continue;
                                try
                                {
                                    double[] ep = (double[])((dynamic)edge).GetTessellation(null);
                                    if (ep == null || ep.Length < 6) continue;
                                    double mx = (ep[0] + ep[ep.Length - 3]) / 2.0;
                                    double my = (ep[1] + ep[ep.Length - 2]) / 2.0;
                                    double mz = (ep[2] + ep[ep.Length - 1]) / 2.0;
                                    double dist = Math.Sqrt(
                                        (mx - tx) * (mx - tx) +
                                        (my - ty) * (my - ty) +
                                        (mz - tz) * (mz - tz));
                                    if (dist < bestDist) { bestDist = dist; bestEdge = edge; }
                                }
                                catch { }
                            }
                        }
                    }
                    if (bestEdge != null && bestDist <= tol * 10)
                    {
                        if (!append) doc.ClearSelection2(true);
                        var sm2 = (SelectionMgr)doc.SelectionManager;
                        var sd  = sm2.CreateSelectData();
                        hit = ((dynamic)bestEdge).Select4(append, sd);
                    }
                }
                if (!hit) throw new Exception(
                    $"selectEdgeByPoint: no edge found near ({tx:F4}, {ty:F4}, {tz:F4}) within tolerance {tol}");
                var sm = (SelectionMgr)doc.SelectionManager;
                var selObj = GetSelectedObjectSafe(sm, 1);
                string featName = null;
                if (selObj is Edge selEdge)
                {
                    try
                    {
                        object twoFaces = selEdge.GetTwoAdjacentFaces2();
                        if (twoFaces is object[] faceArr && faceArr.Length > 0)
                        {
                            var firstFace = faceArr[0] as Face2;
                            if (firstFace != null)
                                featName = TryResolveOwningFeatureNameForFace(doc, firstFace);
                        }
                    }
                    catch { }
                }
                return new { selected = true, x = tx, y = ty, z = tz, featureName = featName };
            }

            case "selectVertexByPoint":
            {
                var doc = RequireActiveModel();
                var tx  = GetDouble(input, "x", 0);
                var ty  = GetDouble(input, "y", 0);
                var tz  = GetDouble(input, "z", 0);
                var tol = GetDouble(input, "tolerance", 0.005);
                var append = GetBool(input, "append", false);
                if (!append) doc.ClearSelection2(true);
                var ext = (ModelDocExtension)doc.Extension;
                bool hit = ext.SelectByRay(
                    tx + tol, ty + tol, tz + tol,
                    -1, -1, -1,
                    tol,
                    (int)swSelectType_e.swSelVERTICES,
                    append, 0, 0);
                if (!hit)
                {
                    PartDoc part = null;
                    if (doc.GetType() == (int)swDocumentTypes_e.swDocPART)
                        part = (PartDoc)doc;
                    object vBodies = part != null
                        ? part.GetBodies2((int)swBodyType_e.swSolidBody, true)
                        : null;
                    Vertex bestVertex = null;
                    double bestDist   = double.MaxValue;
                    if (vBodies is object[] bodies)
                    {
                        foreach (Body2 body in bodies)
                        {
                            if (body == null) continue;
                            object vVerts = body.GetVertices();
                            if (!(vVerts is object[] verts)) continue;
                            foreach (var vo in verts)
                            {
                                if (!(vo is Vertex vtx)) continue;
                                try
                                {
                                    double[] pt = (double[])((dynamic)vtx).GetPoint();
                                    if (pt == null || pt.Length < 3) continue;
                                    double dist = Math.Sqrt(
                                        (pt[0] - tx) * (pt[0] - tx) +
                                        (pt[1] - ty) * (pt[1] - ty) +
                                        (pt[2] - tz) * (pt[2] - tz));
                                    if (dist < bestDist) { bestDist = dist; bestVertex = vtx; }
                                }
                                catch { }
                            }
                        }
                    }
                    if (bestVertex != null && bestDist <= tol * 10)
                    {
                        if (!append) doc.ClearSelection2(true);
                        var sm2 = (SelectionMgr)doc.SelectionManager;
                        var sd  = sm2.CreateSelectData();
                        hit = ((dynamic)bestVertex).Select4(append, sd);
                    }
                }
                if (!hit) throw new Exception(
                    $"selectVertexByPoint: no vertex found near ({tx:F4}, {ty:F4}, {tz:F4}) within tolerance {tol}");
                return new { selected = true, x = tx, y = ty, z = tz };
            }

            // ── Material & Properties ─────────────────────────────────────────

            case "getMaterial":
                {
                    var doc = RequireActiveModel();
                if (doc.GetType() == (int)swDocumentTypes_e.swDocPART)
                {
                    var part = (PartDoc)doc;
                    var name = part.GetMaterialPropertyName2("", out string db);
                    return new { material = name, database = db, assigned = !string.IsNullOrWhiteSpace(name) };
                }
                return new { material = doc.MaterialIdName ?? "", assigned = false };
            }

            case "setMaterial":
            {
                var doc = RequireActiveModel();
                var mat = GetString(input, "materialName", "");
                var db = GetString(input, "database", "SolidWorks Materials");
                if (string.IsNullOrWhiteSpace(mat)) throw new Exception("materialName is required");
                if (doc.GetType() != (int)swDocumentTypes_e.swDocPART)
                    throw new Exception("setMaterial requires an active part document");
                var part = (PartDoc)doc;
                part.SetMaterialPropertyName2("", db, mat);
                doc.ForceRebuild3(false);
                var verifyName = part.GetMaterialPropertyName2("", out string verifyDb);
                if (string.IsNullOrWhiteSpace(verifyName))
                {
                    var matLower = mat.ToLowerInvariant().Replace(" ", "").Replace(",", "");
                    var dbPath2  = Path.GetDirectoryName(swApp.GetExecutablePath());
                    var matDir2  = Path.Combine(dbPath2, "lang", "english", "sldmaterials");
                    if (!Directory.Exists(matDir2)) matDir2 = Path.Combine(dbPath2, "lang", "english");
                    if (!Directory.Exists(matDir2)) matDir2 = dbPath2;
                    var matFiles2 = Directory.GetFiles(matDir2, "*.sldmat", SearchOption.AllDirectories);
                    string foundDb = null, foundMat = null;
                    foreach (var mf in matFiles2)
                    {
                        var xml2 = File.ReadAllText(mf);
                        var rx2 = System.Text.RegularExpressions.Regex.Matches(xml2,
                            @"<material\s+name=""([^""]+)""",
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        foreach (System.Text.RegularExpressions.Match m2 in rx2)
                        {
                            var candidate = m2.Groups[1].Value;
                            var cLower = candidate.ToLowerInvariant().Replace(" ", "").Replace(",", "");
                            if (string.Equals(candidate, mat, StringComparison.OrdinalIgnoreCase)
                                || cLower.Contains(matLower) || matLower.Contains(cLower))
                            {
                                foundDb  = Path.GetFileNameWithoutExtension(mf);
                                foundMat = candidate;
                                break;
                            }
                        }
                        if (foundMat != null) break;
                    }
                    if (foundMat != null)
                    {
                        part.SetMaterialPropertyName2("", foundDb, foundMat);
                        doc.ForceRebuild3(false);
                        verifyName = part.GetMaterialPropertyName2("", out verifyDb);
                    }
                }
                if (string.IsNullOrWhiteSpace(verifyName))
                    throw new Exception($"setMaterial: could not assign '{mat}' — material not found in any database");
                return new { materialSet = verifyName, database = verifyDb };
            }

            case "removeMaterial":
            {
                var doc = RequireActiveModel();
                if (doc.GetType() == (int)swDocumentTypes_e.swDocPART)
                {
                    var part = (PartDoc)doc;
                    part.SetMaterialPropertyName2("", "", "");
                    doc.ForceRebuild3(false);
                }
                else
                {
                    doc.Extension.RemoveMaterialProperty(
                        (int)swInConfigurationOpts_e.swThisConfiguration, null);
                }
                return new { materialRemoved = true };
            }

            case "getMassProperties":
            {
                var doc = RequireActiveModel();
                var mp = (MassProperty)doc.Extension.CreateMassProperty();
                if (mp == null) throw new Exception("Could not create mass property — assign a material first");
                mp.UseSystemUnits = true;
                // Force recalculate
                var bodies = new object[0];
                mp.SetCoordinateSystem(null);
                return new
                {
                    mass = mp.Mass,
                    volume = mp.Volume,
                    surfaceArea = mp.SurfaceArea,
                    density = mp.Density,
                    centerOfMass = mp.CenterOfMass,
                    unitsKg = true
                };
            }

            case "getCustomProperties":
            {
                var doc = RequireActiveModel();
                var cfg = GetString(input, "configuration", "");
                var cpm = doc.Extension.CustomPropertyManager[string.IsNullOrEmpty(cfg) ? "" : cfg];
                if (cpm == null) return new { properties = new List<object>() };
                var keys = (string[])cpm.GetNames();
                var list = new List<object>();
                if (keys != null)
                {
                    foreach (var k in keys)
                    {
                        bool resolved = false; string val = "", rVal = "";
                        cpm.Get5(k, false, out val, out rVal, out resolved);
                        list.Add(new { name = k, value = val, resolvedValue = rVal });
                    }
                }
                return new { properties = list };
            }

            case "setCustomProperty":
            {
                var doc = RequireActiveModel();
                var cfg = GetString(input, "configuration", "");
                var pn = GetString(input, "name", "");
                var pv = GetString(input, "value", "");
                var cpm = doc.Extension.CustomPropertyManager[string.IsNullOrEmpty(cfg) ? "" : cfg];
                if (cpm == null) throw new Exception("Custom property manager not available");
                cpm.Add3(pn, (int)swCustomInfoType_e.swCustomInfoText, pv,
                    (int)swCustomPropertyAddOption_e.swCustomPropertyDeleteAndAdd);
                return new { propertySet = pn, value = pv };
            }

            case "deleteCustomProperty":
            {
                var doc = RequireActiveModel();
                var cfg = GetString(input, "configuration", "");
                var pn = GetString(input, "name", "");
                var cpm = doc.Extension.CustomPropertyManager[string.IsNullOrEmpty(cfg) ? "" : cfg];
                if (cpm == null) throw new Exception("Custom property manager not available");
                cpm.Delete2(pn);
                return new { propertyDeleted = pn };
            }

            case "getMomentOfInertia":
            {
                var doc = RequireActiveModel();
                var cfg = GetString(input, "configuration", "");
                var mp = (MassProperty)doc.Extension.CreateMassProperty();
                if (mp == null) throw new Exception("Could not create mass property — assign a material first");
                mp.UseSystemUnits = true;
                if (!string.IsNullOrWhiteSpace(cfg))
                    mp.SetCoordinateSystem(null);

                // GetMomentOfInertia returns a 9-element array [Lxx,Lxy,Lxz, Lyx,Lyy,Lyz, Lzx,Lzy,Lzz]
                // relative to the center of mass coordinate system
                double[] moi = null;
                try
                {
                    object moiObj = mp.GetMomentOfInertia(
                        (int)swMassPropertyMoment_e.swMassPropertyMomentAboutCenterOfMass);
                    moi = moiObj as double[];
                    if (moi == null && moiObj is object[] arr)
                    {
                        moi = new double[arr.Length];
                        for (int i = 0; i < arr.Length; i++)
                            moi[i] = Convert.ToDouble(arr[i]);
                    }
                }
                catch (Exception ex)
                {
                    throw new Exception("getMomentOfInertia failed: " + ex.Message);
                }
                if (moi == null || moi.Length < 9)
                    throw new Exception("Moment of inertia data unavailable — assign a material first");

                return new
                {
                    Lxx = moi[0], Lxy = moi[1], Lxz = moi[2],
                    Lyx = moi[3], Lyy = moi[4], Lyz = moi[5],
                    Lzx = moi[6], Lzy = moi[7], Lzz = moi[8],
                    unitsKgM2 = true
                };
            }

            case "getMaterialProperties":
            {
                var materialName = GetString(input, "materialName", "");
                var database     = GetString(input, "database", "SolidWorks Materials");
                if (string.IsNullOrWhiteSpace(materialName)) throw new Exception("materialName is required");

                // Find the .sldmat file — same approach as listMaterials
                var dbPath  = Path.GetDirectoryName(swApp.GetExecutablePath());
                var matDir  = Path.Combine(dbPath, "lang", "english", "sldmaterials");
                if (!Directory.Exists(matDir)) matDir = Path.Combine(dbPath, "lang", "english");
                if (!Directory.Exists(matDir)) matDir = Path.Combine(dbPath, "data");

                var matFiles = Directory.GetFiles(
                    Directory.Exists(matDir) ? matDir : dbPath,
                    "*.sldmat", SearchOption.AllDirectories);

                string targetFile = null;
                foreach (var f in matFiles)
                {
                    if (Path.GetFileNameWithoutExtension(f)
                            .IndexOf(database.Replace(" ", ""), StringComparison.OrdinalIgnoreCase) >= 0
                        || database.IndexOf(Path.GetFileNameWithoutExtension(f),
                            StringComparison.OrdinalIgnoreCase) >= 0)
                    { targetFile = f; break; }
                }
                if (targetFile == null && matFiles.Length > 0) targetFile = matFiles[0];
                if (targetFile == null) throw new Exception("No material database file found");

                var xml = File.ReadAllText(targetFile);

                // Find the specific material block: <material name="Steel, Alloy" ...>...</material>
                var matPattern = new System.Text.RegularExpressions.Regex(
                    @"<material\s+name=""" + System.Text.RegularExpressions.Regex.Escape(materialName)
                    + @"""[^>]*>(.*?)</material>",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase |
                    System.Text.RegularExpressions.RegexOptions.Singleline);

                var matMatch = matPattern.Match(xml);
                if (!matMatch.Success)
                {
                    var matLowerSearch = materialName.ToLowerInvariant().Replace(" ", "").Replace(",", "");
                    var allMats = System.Text.RegularExpressions.Regex.Matches(xml,
                        @"<material\s+name=""([^""]+)""",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    string bestMatch = null;
                    foreach (System.Text.RegularExpressions.Match m in allMats)
                    {
                        var candidate = m.Groups[1].Value;
                        var cLower = candidate.ToLowerInvariant().Replace(" ", "").Replace(",", "");
                        if (cLower.Contains(matLowerSearch) || matLowerSearch.Contains(cLower))
                        { bestMatch = candidate; break; }
                    }
                    if (bestMatch != null)
                    {
                        var fuzzyPattern = new System.Text.RegularExpressions.Regex(
                            @"<material\s+name=""" + System.Text.RegularExpressions.Regex.Escape(bestMatch)
                            + @"""[^>]*>(.*?)</material>",
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase |
                            System.Text.RegularExpressions.RegexOptions.Singleline);
                        matMatch = fuzzyPattern.Match(xml);
                        if (matMatch.Success) materialName = bestMatch;
                    }
                    if (!matMatch.Success) throw new Exception(
                        $"Material '{materialName}' not found in database '{database}'");
                }

                var matBlock = matMatch.Value;

                // Helper to extract a property value: <physicalproperties><prop name="DENS" value="7800"/>
                double ExtractProp(string propName)
                {
                    var m = System.Text.RegularExpressions.Regex.Match(matBlock,
                        @"name=""" + System.Text.RegularExpressions.Regex.Escape(propName) + @"""\s+value=""([^""]+)""",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (m.Success && double.TryParse(m.Groups[1].Value,
                        System.Globalization.NumberStyles.Any,
                        System.Globalization.CultureInfo.InvariantCulture, out double v)) return v;
                    return 0;
                }

                var density        = ExtractProp("Density");
                var elasticModulus = ExtractProp("Elastic Modulus");
                var yieldStrength  = ExtractProp("Yield Strength");
                var poissonsRatio  = ExtractProp("Poisson's Ratio");
                var thermalExpansion = ExtractProp("Thermal Expansion Coefficient");
                var tensileStrength  = ExtractProp("Tensile Strength");

                return new
                {
                    materialName,
                    database,
                    materialFile    = Path.GetFileName(targetFile),
                    density,           // kg/m³
                    elasticModulus,    // N/m²
                    yieldStrength,     // N/m²
                    tensileStrength,   // N/m²
                    poissonsRatio,
                    thermalExpansion,  // /K
                    unitsMetric = true
                };
            }

            case "listMaterials":
            {
                var database = GetString(input, "database", "SolidWorks Materials");

                // SW material database path is in the install directory
                // We enumerate via the application's material database files
                var dbPath = swApp.GetExecutablePath();
                dbPath = Path.GetDirectoryName(dbPath);
                // SW material files are .sldmat XML files in lang\english\
                var matDir = Path.Combine(dbPath, "lang", "english");
                var names  = new List<string>();

                if (!Directory.Exists(matDir))
                    matDir = Path.Combine(dbPath, "data");

                // Find the matching .sldmat file
                var matFiles = Directory.GetFiles(
                    Directory.Exists(matDir) ? matDir : dbPath,
                    "*.sldmat",
                    SearchOption.AllDirectories);

                string targetFile = null;
                foreach (var f in matFiles)
                {
                    if (Path.GetFileNameWithoutExtension(f)
                        .IndexOf(database.Replace(" ", ""), StringComparison.OrdinalIgnoreCase) >= 0
                        || database.IndexOf(
                            Path.GetFileNameWithoutExtension(f),
                            StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        targetFile = f;
                        break;
                    }
                }
                // Default to first .sldmat found if no match
                if (targetFile == null && matFiles.Length > 0)
                    targetFile = matFiles[0];

                if (targetFile != null)
                {
                    // Parse the XML — SW material files use <material name="..."> elements
                    try
                    {
                        var xml = File.ReadAllText(targetFile);
                        var matches = System.Text.RegularExpressions.Regex.Matches(
                            xml, @"<material\s+name=""([^""]+)""",
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        foreach (System.Text.RegularExpressions.Match m in matches)
                            if (m.Success) names.Add(m.Groups[1].Value);
                    }
                    catch { }
                }

                return new
                {
                    database,
                    materialFile = targetFile != null ? Path.GetFileName(targetFile) : null,
                    count = names.Count,
                    materials = names
                };
            }

            // ── Measurement ───────────────────────────────────────────────────

            case "measureDistance":
            {
                var doc = RequireActiveModel();
                ExitSketchIfOpen(doc);

                var part = doc as PartDoc;
                if (part == null) throw new Exception("measureDistance: requires an active part");

                var faceIndex1 = GetInt(input, "faceIndex1", -1);
                var faceIndex2 = GetInt(input, "faceIndex2", -1);

                doc.ClearSelection2(true);

                object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
                if (!(vBodies is object[] bodies) || bodies.Length == 0)
                    throw new Exception("measureDistance: no solid bodies found");

                var body = (Body2)bodies[0];
                object vFaces = body.GetFaces();
                if (!(vFaces is object[] faces))
                    throw new Exception("measureDistance: no faces found");

                if (faceIndex1 < 0 || faceIndex1 >= faces.Length)
                    throw new Exception($"measureDistance: faceIndex1 {faceIndex1} out of range (0-{faces.Length-1})");
                if (faceIndex2 < 0 || faceIndex2 >= faces.Length)
                    throw new Exception($"measureDistance: faceIndex2 {faceIndex2} out of range (0-{faces.Length-1})");

                var face1 = faces[faceIndex1] as Face2;
                var face2 = faces[faceIndex2] as Face2;
                if (face1 == null || face2 == null)
                    throw new Exception("measureDistance: could not get face objects");

                // Check if both faces are cylindrical (normal is zero vector)
                double[] n1 = (double[])face1.Normal;
                double[] n2 = (double[])face2.Normal;
                bool isCylindrical1 = n1 != null && Math.Abs(n1[0]) < 0.001 && Math.Abs(n1[1]) < 0.001 && Math.Abs(n1[2]) < 0.001;
                bool isCylindrical2 = n2 != null && Math.Abs(n2[0]) < 0.001 && Math.Abs(n2[1]) < 0.001 && Math.Abs(n2[2]) < 0.001;

                if (isCylindrical1 && isCylindrical2)
                {
                    // For coaxial cylinders, compute radii directly from surface geometry
                    var surf1 = (Surface)face1.GetSurface();
                    var surf2 = (Surface)face2.GetSurface();

                    double[] params1 = (double[])surf1.CylinderParams;
                    double[] params2 = (double[])surf2.CylinderParams;

                    if (params1 == null || params1.Length < 7)
                        throw new Exception("measureDistance: could not get cylinder params for face1");
                    if (params2 == null || params2.Length < 7)
                        throw new Exception("measureDistance: could not get cylinder params for face2");

                    // CylinderParams: [originX, originY, originZ, axisX, axisY, axisZ, radius]
                    double radius1 = params1[6];
                    double radius2 = params2[6];
                    double distance = Math.Abs(radius1 - radius2);

                    return new {
                        distance = Math.Round(distance, 6),
                        distanceMm = Math.Round(distance * 1000, 4),
                        faceIndex1,
                        faceIndex2,
                        method = "cylindrical",
                        radius1Mm = Math.Round(radius1 * 1000, 4),
                        radius2Mm = Math.Round(radius2 * 1000, 4)
                    };
                }
                else
                {
                    // Flat faces — use IMeasure
                    var selMgr = (SelectionMgr)doc.SelectionManager;
                    var sd1 = selMgr.CreateSelectData();
                    sd1.Mark = 1;
                    ((dynamic)face1).Select4(false, sd1);

                    var sd2 = selMgr.CreateSelectData();
                    sd2.Mark = 2;
                    ((dynamic)face2).Select4(true, sd2);

                    var measure = (IMeasure)doc.Extension.CreateMeasure();
                    measure.ArcOption = 0;
                    bool result = measure.Calculate(null);
                    if (!result)
                        throw new Exception("measureDistance: measurement calculation failed");

                    double distance = measure.Distance;
                    doc.ClearSelection2(true);

                    return new {
                        distance = Math.Round(distance, 6),
                        distanceMm = Math.Round(distance * 1000, 4),
                        faceIndex1,
                        faceIndex2,
                        method = "planar"
                    };
                }
            }

            case "measureAngle":
            {
                var doc = RequireActiveModel();
                var ext2m = (ModelDocExtension)doc.Extension;
                doc.ClearSelection2(true);
                SelectFaceFromJsonEntity(doc, ext2m, input, "entity1", false);
                SelectFaceFromJsonEntity(doc, ext2m, input, "entity2", true);
                var measure = (IMeasure)ext2m.CreateMeasure();
                var ok = measure.Calculate(null);
                if (!ok) throw new Exception("Angle measurement failed");
                return new { angle = measure.Angle, angleDeg = measure.Angle * 180 / Math.PI };
            }

            case "measureLength":
            {
                var doc = RequireActiveModel();
                var ext2m = (ModelDocExtension)doc.Extension;
                doc.ClearSelection2(true);
                SelectEdgeNearPoint(doc, ext2m, input, "edgeNear", false);
                var measure = (IMeasure)ext2m.CreateMeasure();
                var ok = measure.Calculate(null);
                if (!ok) throw new Exception("Length measurement failed");
                return new { length = measure.Length };
            }

            case "measureArea":
            {
                var doc = RequireActiveModel();
                var en = GetString(input, "entityName", "");
                var sm2 = (SelectionMgr)doc.SelectionManager;
                if (!string.IsNullOrWhiteSpace(en))
                {
                    doc.ClearSelection2(true);
                    SelectById(doc, en, "FACE", false);
                }
                if (sm2.GetSelectedObjectCount2(-1) == 0)
                    throw new Exception("Area measurement failed — no face selected");
                var measure = (IMeasure)doc.Extension.CreateMeasure();
                var ok = measure.Calculate(null);
                if (!ok) throw new Exception("Area measurement failed");
                return new { area = measure.Area, entity = en };
            }

            case "measureRadius":
            {
                var doc = RequireActiveModel();
                var part = doc as PartDoc;
                if (part == null) throw new Exception("measureRadius: requires an active part");
                var edgeIndex = GetInt(input, "edgeIndex", -1);
                if (edgeIndex < 0) throw new Exception("measureRadius: edgeIndex is required — call getEdges first to find circular edge indices");

                object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, false);
                if (!(vBodies is object[] bodies) || bodies.Length == 0)
                    throw new Exception("measureRadius: no solid bodies found");
                var body = (Body2)bodies[0];
                object vEdges = body.GetEdges();
                if (!(vEdges is object[] edges))
                    throw new Exception("measureRadius: no edges found");
                if (edgeIndex >= edges.Length)
                    throw new Exception($"measureRadius: edgeIndex {edgeIndex} out of range (0-{edges.Length-1})");

                var edge = edges[edgeIndex] as Edge;
                if (edge == null) throw new Exception("measureRadius: could not get edge");
                var curve = edge.GetCurve() as Curve;
                if (curve == null || !curve.IsCircle())
                    throw new Exception($"measureRadius: edge {edgeIndex} is not circular — use getEdges to find edges with type 'circle'");

                double[] cp = curve.CircleParams as double[];
                if (cp == null || cp.Length < 7)
                    throw new Exception($"measureRadius: unexpected CircleParams length {cp?.Length ?? -1}");

                // CircleParams: [cx, cy, cz, nx, ny, nz, radius]
                double radius = cp[6];
                return new { radius, diameter = radius * 2, radiusMm = Math.Round(radius * 1000, 4), diameterMm = Math.Round(radius * 2000, 4) };
            }


            case "measureBoundingBox":
            {
                var doc = RequireActiveModel();
                if (doc.GetType() != (int)swDocumentTypes_e.swDocPART)
                    throw new Exception("Bounding box requires a part document");
                var part = (PartDoc)doc;
                object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
                if (!(vBodies is object[] arr) || arr.Length == 0)
                    throw new Exception("No solid bodies found");
                var body = (Body2)arr[0];
                var bb = (double[])body.GetBodyBox();
                // bb: [xMin, yMin, zMin, xMax, yMax, zMax]
                var sizeX = bb[3] - bb[0];
                var sizeY = bb[4] - bb[1];
                var sizeZ = bb[5] - bb[2];
                return new
                {
                    sizeX, sizeY, sizeZ,
                    minX = bb[0], minY = bb[1], minZ = bb[2],
                    maxX = bb[3], maxY = bb[4], maxZ = bb[5]
                };
            }

            case "getSectionProperties":
            {
                var doc = RequireActiveModel();
                var en = GetString(input, "entityName", "");
                doc.ClearSelection2(true);
                SelectById(doc, en, "FACE", false);
                double[] props = null;
                try
                {
                    object vProps = doc.Extension.GetSectionProperties(Missing.Value);
                    props = vProps as double[];
                }
                catch { }
                if (props == null || props.Length == 0)
                    throw new Exception("Section properties unavailable — ensure a face is selected");
                return new
                {
                    area = props.Length > 0 ? props[0] : 0,
                    centroidX = props.Length > 1 ? props[1] : 0,
                    centroidY = props.Length > 2 ? props[2] : 0,
                    Ixx = props.Length > 3 ? props[3] : 0,
                    Iyy = props.Length > 4 ? props[4] : 0,
                    Ixy = props.Length > 5 ? props[5] : 0,
                    entity = en
                };
                }  

            case "analyzeDraft":
            {
                var doc = RequireActiveModel();
                if (doc.GetType() != (int)swDocumentTypes_e.swDocPART)
                    throw new Exception("analyzeDraft requires a part document");
                var nx = GetDouble(input, "pullDirX", 0);
                var ny = GetDouble(input, "pullDirY", 1);
                var nz = GetDouble(input, "pullDirZ", 0);
                var minAngleDeg = GetDouble(input, "minAngle", 1.0);
                var minAngleRad = minAngleDeg * Math.PI / 180.0;
                var part = (PartDoc)doc;
                object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
                if (!(vBodies is object[] bodies) || bodies.Length == 0)
                    throw new Exception("No solid bodies found");
                var okFaces = new List<object>();
                var insufficientFaces = new List<object>();
                var negativeFaces = new List<object>();
                // Normalize pull direction
                double len = Math.Sqrt(nx*nx + ny*ny + nz*nz);
                if (len < 1e-10) throw new Exception("Pull direction vector magnitude is zero");
                nx /= len; ny /= len; nz /= len;
                int faceIdx = 0;
                foreach (Body2 body in bodies)
                {
                    if (body == null) continue;
                    object vFaces = body.GetFaces();
                    if (!(vFaces is object[] faces)) continue;
                    foreach (var fo in faces)
                    {
                        if (!(fo is Face2 face)) continue;
                        var normal = (double[])face.Normal;
                        if (normal == null || normal.Length < 3) { faceIdx++; continue; }
                        // dot of face normal with pull direction
                        double dot = normal[0]*nx + normal[1]*ny + normal[2]*nz;
                        // angle from parting plane = asin(|dot|), draft angle from pull = acos(|dot|) - 90°
                        // Simpler: angle between face normal and pull dir = acos(dot)
                        // Draft angle = 90° - acos(|dot|) = asin(|dot|)
                        double draftAngleRad = Math.Asin(Math.Abs(dot));
                        double draftAngleDeg = draftAngleRad * 180.0 / Math.PI;
                        var featureName = TryResolveOwningFeatureNameForFace(doc, face);
                        var faceInfo = new
                        {
                            index = faceIdx,
                            draftAngleDeg = Math.Round(draftAngleDeg, 3),
                            normalX = Math.Round(normal[0], 4),
                            normalY = Math.Round(normal[1], 4),
                            normalZ = Math.Round(normal[2], 4),
                            area = Math.Round(face.GetArea(), 6),
                            featureName
                        };
                        if (dot < 0)
                            negativeFaces.Add(faceInfo); // faces pointing against pull = undercut
                        else if (draftAngleRad < minAngleRad)
                            insufficientFaces.Add(faceInfo);
                        else
                            okFaces.Add(faceInfo);
                        faceIdx++;
                    }
                }
                return new
                {
                    pullDirection = new { x = nx, y = ny, z = nz },
                    minAngleDeg,
                    totalFaces = faceIdx,
                    okCount = okFaces.Count,
                    insufficientCount = insufficientFaces.Count,
                    negativeCount = negativeFaces.Count,
                    ok = okFaces,
                    insufficient = insufficientFaces,
                    negative = negativeFaces
                };
            }

            case "measureWallThickness":
            {
                var doc = RequireActiveModel();
                if (doc.GetType() != (int)swDocumentTypes_e.swDocPART)
                    throw new Exception("measureWallThickness requires a part document");

                var faceNames    = GetStringArray(input, "faceNames");
                var minThickness = GetDouble(input, "minThickness", 0);
                var part         = (PartDoc)doc;

                object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
                if (!(vBodies is object[] bodies) || bodies.Length == 0)
                    throw new Exception("No solid bodies found");

                // Use the measure tool to approximate wall thickness between face pairs
                var measure = (IMeasure)doc.Extension.CreateMeasure();
                var results = new List<object>();

                foreach (Body2 body in bodies)
                {
                    if (body == null) continue;
                    object vFaces = body.GetFaces();
                    if (!(vFaces is object[] faces)) continue;

                    // Build list of faces with normals
                    var faceInfos = new List<(Face2 face, double[] normal, string featName)>();
                    foreach (var fo in faces)
                    {
                        if (!(fo is Face2 f)) continue;
                        double[] n = (double[])f.Normal;
                        if (n == null || n.Length < 3) continue;
                        var fn = TryResolveOwningFeatureNameForFace(doc, f);
                        if (faceNames.Length > 0 &&
                            !Array.Exists(faceNames, name =>
                                string.Equals(name, fn, StringComparison.OrdinalIgnoreCase)))
                            continue;
                        faceInfos.Add((f, n, fn));
                    }

                    // Find opposing face pairs (normals roughly antiparallel)
                    var paired = new HashSet<int>();
                    for (int i = 0; i < faceInfos.Count; i++)
                    {
                        if (paired.Contains(i)) continue;
                        var (f1, n1, fn1) = faceInfos[i];
                        for (int j = i + 1; j < faceInfos.Count; j++)
                        {
                            if (paired.Contains(j)) continue;
                            var (f2, n2, fn2) = faceInfos[j];
                            double dot = n1[0]*n2[0] + n1[1]*n2[1] + n1[2]*n2[2];
                            if (dot > -0.95) continue; // not antiparallel enough

                            // Measure distance between the two opposing faces
                            try
                            {
                                doc.ClearSelection2(true);
                                var sm2 = (SelectionMgr)doc.SelectionManager;
                                var sd  = sm2.CreateSelectData();
                                ((dynamic)f1).Select4(false, sd);
                                ((dynamic)f2).Select4(true,  sd);
                                measure.ArcOption = 0;
                                if (!measure.Calculate(null)) continue;
                                double thickness = measure.Distance;
                                results.Add(new
                                {
                                    face1 = fn1,
                                    face2 = fn2,
                                    thickness = Math.Round(thickness, 6),
                                    belowMinimum = minThickness > 0 && thickness < minThickness
                                });
                                paired.Add(i);
                                paired.Add(j);
                            }
                            catch { }
                        }
                    }
                }

                doc.ClearSelection2(true);
                int belowCount = 0;
                foreach (var r in results)
                {
                    if ((bool)r.GetType().GetProperty("belowMinimum").GetValue(r))
                        belowCount++;
                }
                return new { faceCount = results.Count, minThickness, belowMinCount = belowCount, faces = results };
            }

            case "measureDiameter":
            {
                var doc = RequireActiveModel();
                var part = doc as PartDoc;
                if (part == null) throw new Exception("measureDiameter: requires an active part");
                var edgeIndex = GetInt(input, "edgeIndex", -1);
                if (edgeIndex < 0) throw new Exception("measureDiameter: edgeIndex is required — call getEdges first to find circular edge indices");

                object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, false);
                if (!(vBodies is object[] bodies) || bodies.Length == 0)
                    throw new Exception("measureDiameter: no solid bodies found");
                var body = (Body2)bodies[0];
                object vEdges = body.GetEdges();
                if (!(vEdges is object[] edges))
                    throw new Exception("measureDiameter: no edges found");
                if (edgeIndex >= edges.Length)
                    throw new Exception($"measureDiameter: edgeIndex {edgeIndex} out of range (0-{edges.Length-1})");

                var edge = edges[edgeIndex] as Edge;
                if (edge == null) throw new Exception("measureDiameter: could not get edge");
                var curve = edge.GetCurve() as Curve;
                if (curve == null || !curve.IsCircle())
                    throw new Exception($"measureDiameter: edge {edgeIndex} is not circular — use getEdges to find edges with type 'circle'");

                double[] cp = curve.CircleParams as double[];
                if (cp == null || cp.Length < 7)
                    throw new Exception($"measureDiameter: unexpected CircleParams length {cp?.Length ?? -1}");

                // CircleParams: [cx, cy, cz, nx, ny, nz, radius]
                double radius = cp[6];
                return new { diameter = radius * 2, radius, diameterMm = Math.Round(radius * 2000, 4), radiusMm = Math.Round(radius * 1000, 4) };
            }

            case "checkInterference":
            {
                var doc   = RequireActiveModel();
                var body1 = GetString(input, "body1", "");
                var body2 = GetString(input, "body2", "");

                if (doc.GetType() == (int)swDocumentTypes_e.swDocPART)
                {
                    // Part interference — between specific bodies or all bodies
                    var part = (PartDoc)doc;
                    object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
                    if (!(vBodies is object[] bodies) || bodies.Length < 2)
                        return new { interferenceCount = 0, note = "Part has fewer than 2 solid bodies — no interference possible" };

                    // Filter to requested bodies if specified
                    var checkBodies = new List<Body2>();
                    foreach (Body2 b in bodies)
                    {
                        if (b == null) continue;
                        if (string.IsNullOrWhiteSpace(body1) && string.IsNullOrWhiteSpace(body2))
                            checkBodies.Add(b);
                        else if (string.Equals(b.Name, body1, StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(b.Name, body2, StringComparison.OrdinalIgnoreCase))
                            checkBodies.Add(b);
                    }

                    if (checkBodies.Count < 2)
                        throw new Exception("Could not find the specified bodies for interference check");

                    // Use IBody2.GetIntersection to check pairs
                    var interferenceList = new List<object>();
                    for (int i = 0; i < checkBodies.Count - 1; i++)
                    {
                        for (int j = i + 1; j < checkBodies.Count; j++)
                        {
                            try
                            {
                                int err = 0;
                                object interBody = checkBodies[i].Operations2(
                                (int)swBodyOperationType_e.SWBODYINTERSECT, checkBodies[j], out err);
                                if (interBody is object[] interBodies && interBodies.Length > 0 && err == 0)
                                {
                                    double vol = 0;
                                    try
                                    {
                                        var mp2 = (MassProperty)doc.Extension.CreateMassProperty();
                                        if (mp2 != null) vol = mp2.Volume;
                                    }
                                    catch { }
                                    interferenceList.Add(new
                                    {
                                        body1Name = checkBodies[i].Name,
                                        body2Name = checkBodies[j].Name,
                                        hasInterference = true,
                                        volume = vol
                                    });
                                }
                                else
                                {
                                    interferenceList.Add(new
                                    {
                                        body1Name = checkBodies[i].Name,
                                        body2Name = checkBodies[j].Name,
                                        hasInterference = false,
                                        volume = 0.0
                                    });
                                }
                            }
                            catch { }
                        }
                    }
                    int ifCount = 0;
                    foreach (var r in interferenceList)
                        if ((bool)r.GetType().GetProperty("hasInterference").GetValue(r)) ifCount++;
                    return new { interferenceCount = ifCount, pairs = interferenceList };
                }
                else if (doc.GetType() == (int)swDocumentTypes_e.swDocASSEMBLY)
                {
                    // Assembly interference — use built-in interference detection
                    var asm = (AssemblyDoc)doc;
                    doc.ClearSelection2(true);
                    asm.ToolsCheckInterference();
                    return new { interferenceCount = -1, note = "Assembly interference check launched — call captureScreenshot to review results in the SolidWorks viewport" };                }
                else
                {
                    throw new Exception("checkInterference requires a part or assembly document");
                }
            }

            case "measureByPoints":
            {
                var x1 = GetDouble(input, "x1", 0);
                var y1 = GetDouble(input, "y1", 0);
                var z1 = GetDouble(input, "z1", 0);
                var x2 = GetDouble(input, "x2", 0);
                var y2 = GetDouble(input, "y2", 0);
                var z2 = GetDouble(input, "z2", 0);

                var dx = x2 - x1;
                var dy = y2 - y1;
                var dz = z2 - z1;
                var distance = Math.Sqrt(dx * dx + dy * dy + dz * dz);

                return new
                {
                    distance,
                    dx, dy, dz,
                    point1 = new { x = x1, y = y1, z = z1 },
                    point2 = new { x = x2, y = y2, z = z2 }
                };
            }

        // ── Reference Geometry ────────────────────────────────────────────────────────

        case "createOffsetPlane":
        {
            var doc = RequireActiveModel();
            var referencePlane = GetString(input, "referencePlane", "");
            var offset = GetDouble(input, "offset", 0);
            var planeName = GetString(input, "planeName", "");

            if (string.IsNullOrWhiteSpace(referencePlane))
                throw new Exception("createOffsetPlane: referencePlane is required");

            doc.ClearSelection2(true);
            var ext = (ModelDocExtension)doc.Extension;

            // Try selecting as a plane first, then as a face
            bool selected = ext.SelectByID2(referencePlane, "PLANE", 0, 0, 0, false, 0, null, 0);
            if (!selected)
                selected = ext.SelectByID2(referencePlane, "FACE", 0, 0, 0, false, 0, null, 0);
            if (!selected)
                throw new Exception($"createOffsetPlane: could not find plane or face '{referencePlane}'");

            var fm = (FeatureManager)doc.FeatureManager;
            var plane = fm.InsertRefPlane(8, offset, 0, 0, 0, 0) as Feature;
            if (plane == null)
                throw new Exception("createOffsetPlane: failed to create reference plane");

            if (!string.IsNullOrWhiteSpace(planeName))
            {
                plane.Name = planeName;
            }

            doc.ClearSelection2(true);
            return new { created = plane.Name, offset, referencePlane };
        }

        case "createAnglePlane":
        {
            var doc = RequireActiveModel();
            var referenceFaceIndex = GetInt(input, "referenceFaceIndex", -1);
            var referenceEdgeIndex = GetInt(input, "referenceEdgeIndex", -1);
            var angle = GetDouble(input, "angle", 45);
            var planeName = GetString(input, "planeName", "");

            if (referenceFaceIndex < 0)
                throw new Exception("createAnglePlane: referenceFaceIndex is required — call getFaces first");
            if (referenceEdgeIndex < 0)
                throw new Exception("createAnglePlane: referenceEdgeIndex is required — call getEdges first");

            var part = doc as PartDoc;
            if (part == null) throw new Exception("createAnglePlane: requires an active part");

            doc.ClearSelection2(true);

            object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
            if (!(vBodies is object[] bodies) || bodies.Length == 0)
                throw new Exception("createAnglePlane: no solid bodies found");
            var body = (Body2)bodies[0];

            // Get face and select with mark 0
            object vFaces = body.GetFaces();
            if (!(vFaces is object[] faces))
                throw new Exception("createAnglePlane: no faces found");
            if (referenceFaceIndex < 0 || referenceFaceIndex >= faces.Length)
                throw new Exception($"createAnglePlane: referenceFaceIndex {referenceFaceIndex} out of range (0-{faces.Length - 1})");
            var face = faces[referenceFaceIndex] as Face2;
            if (face == null) throw new Exception("createAnglePlane: could not get face object");

            var selMgr = (SelectionMgr)doc.SelectionManager;
            var sdFace = selMgr.CreateSelectData();
            sdFace.Mark = 0;
            ((dynamic)face).Select4(false, sdFace);

            // Get edge and select with mark 1
            object vEdges = body.GetEdges();
            if (!(vEdges is object[] edges))
                throw new Exception("createAnglePlane: no edges found");
            if (referenceEdgeIndex < 0 || referenceEdgeIndex >= edges.Length)
                throw new Exception($"createAnglePlane: referenceEdgeIndex {referenceEdgeIndex} out of range (0-{edges.Length - 1})");
            var edge = edges[referenceEdgeIndex] as Edge;
            if (edge == null) throw new Exception("createAnglePlane: could not get edge object");

            var sdEdge = selMgr.CreateSelectData();
            sdEdge.Mark = 1;
            ((dynamic)edge).Select4(true, sdEdge);

            var fm = (FeatureManager)doc.FeatureManager;
            double angleRad = angle * Math.PI / 180.0;
            var plane = fm.InsertRefPlane(16, angleRad, 4, 0, 0, 0) as Feature;
            if (plane == null)
                throw new Exception("createAnglePlane: failed to create angled reference plane");

            if (!string.IsNullOrWhiteSpace(planeName))
                plane.Name = planeName;

            doc.ClearSelection2(true);
            return new { created = plane.Name, angle, referenceFaceIndex, referenceEdgeIndex };
        }

        case "createMidplane":
        {
            var doc = RequireActiveModel();
            var faceIndex1 = GetInt(input, "faceIndex1", -1);
            var faceIndex2 = GetInt(input, "faceIndex2", -1);
            var planeName = GetString(input, "planeName", "");

            if (faceIndex1 < 0) throw new Exception("createMidplane: faceIndex1 is required — call getFaces first");
            if (faceIndex2 < 0) throw new Exception("createMidplane: faceIndex2 is required — call getFaces first");

            var part = doc as PartDoc;
            if (part == null) throw new Exception("createMidplane: requires an active part");

            doc.ClearSelection2(true);

            object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
            if (!(vBodies is object[] bodies) || bodies.Length == 0)
                throw new Exception("createMidplane: no solid bodies found");
            var body = (Body2)bodies[0];

            object vFaces = body.GetFaces();
            if (!(vFaces is object[] faces))
                throw new Exception("createMidplane: no faces found");

            if (faceIndex1 < 0 || faceIndex1 >= faces.Length)
                throw new Exception($"createMidplane: faceIndex1 {faceIndex1} out of range (0-{faces.Length - 1})");
            if (faceIndex2 < 0 || faceIndex2 >= faces.Length)
                throw new Exception($"createMidplane: faceIndex2 {faceIndex2} out of range (0-{faces.Length - 1})");

            var face1 = faces[faceIndex1] as Face2;
            var face2 = faces[faceIndex2] as Face2;
            if (face1 == null || face2 == null)
                throw new Exception("createMidplane: could not get face objects");

            var selMgr = (SelectionMgr)doc.SelectionManager;

            var sd1 = selMgr.CreateSelectData();
            sd1.Mark = 0;
            ((dynamic)face1).Select4(false, sd1);

            var sd2 = selMgr.CreateSelectData();
            sd2.Mark = 1;
            ((dynamic)face2).Select4(true, sd2);

            var fm = (FeatureManager)doc.FeatureManager;
            var plane = fm.InsertRefPlane(128, 0, 128, 0, 0, 0) as Feature;
            if (plane == null)
                throw new Exception("createMidplane: failed to create midplane — ensure the two faces are parallel");

            if (!string.IsNullOrWhiteSpace(planeName))
                plane.Name = planeName;

            doc.ClearSelection2(true);
            return new { created = plane.Name, faceIndex1, faceIndex2 };
        }

        case "createPlaneThrough3Points":
        {
            var doc = RequireActiveModel();
            var planeName = GetString(input, "planeName", "");

            // Get three points
            double x1 = 0, y1 = 0, z1 = 0;
            double x2 = 0, y2 = 0, z2 = 0;
            double x3 = 0, y3 = 0, z3 = 0;

            if (input.TryGetProperty("point1", out var p1El))
            {
                x1 = GetDouble(p1El, "x", 0);
                y1 = GetDouble(p1El, "y", 0);
                z1 = GetDouble(p1El, "z", 0);
            }
            else throw new Exception("createPlaneThrough3Points: point1 is required");

            if (input.TryGetProperty("point2", out var p2El))
            {
                x2 = GetDouble(p2El, "x", 0);
                y2 = GetDouble(p2El, "y", 0);
                z2 = GetDouble(p2El, "z", 0);
            }
            else throw new Exception("createPlaneThrough3Points: point2 is required");

            if (input.TryGetProperty("point3", out var p3El))
            {
                x3 = GetDouble(p3El, "x", 0);
                y3 = GetDouble(p3El, "y", 0);
                z3 = GetDouble(p3El, "z", 0);
            }
            else throw new Exception("createPlaneThrough3Points: point3 is required");

            var part = doc as PartDoc;
            if (part == null) throw new Exception("createPlaneThrough3Points: requires an active part");

            doc.ClearSelection2(true);
            var ext = (ModelDocExtension)doc.Extension;

            // Find nearest vertex to each point and select with marks 0, 1, 2
            object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
            if (!(vBodies is object[] bodies) || bodies.Length == 0)
                throw new Exception("createPlaneThrough3Points: no solid bodies found");

            Vertex FindNearestVertex(double px, double py, double pz)
            {
                Vertex best = null;
                double bestDist = double.MaxValue;
                foreach (var bObj in bodies)
                {
                    if (!(bObj is Body2 b)) continue;
                    object vVerts = b.GetVertices();
                    if (!(vVerts is object[] verts)) continue;
                    foreach (var vObj in verts)
                    {
                        if (!(vObj is Vertex v)) continue;
                        double[] pt = v.GetPoint() as double[];
                        if (pt == null || pt.Length < 3) continue;
                        double dx = pt[0] - px, dy = pt[1] - py, dz = pt[2] - pz;
                        double dist = Math.Sqrt(dx*dx + dy*dy + dz*dz);
                        if (dist < bestDist) { bestDist = dist; best = v; }
                    }
                }
                return best;
            }

            var v1 = FindNearestVertex(x1, y1, z1);
            var v2 = FindNearestVertex(x2, y2, z2);
            var v3 = FindNearestVertex(x3, y3, z3);

            if (v1 == null || v2 == null || v3 == null)
                throw new Exception("createPlaneThrough3Points: could not find vertices near the specified points");

            var selMgr = (SelectionMgr)doc.SelectionManager;

            var sd1 = selMgr.CreateSelectData(); sd1.Mark = 0;
            ((dynamic)v1).Select4(false, sd1);
            var sd2 = selMgr.CreateSelectData(); sd2.Mark = 1;
            ((dynamic)v2).Select4(true, sd2);
            var sd3 = selMgr.CreateSelectData(); sd3.Mark = 2;
            ((dynamic)v3).Select4(true, sd3);

            var fm = (FeatureManager)doc.FeatureManager;
            var plane = fm.InsertRefPlane(4, 0, 4, 0, 4, 0) as Feature;
            if (plane == null)
                throw new Exception("createPlaneThrough3Points: failed to create plane — ensure the three points are not collinear");

            if (!string.IsNullOrWhiteSpace(planeName))
                plane.Name = planeName;

            doc.ClearSelection2(true);
            return new { created = plane.Name, point1 = new{x=x1,y=y1,z=z1}, point2 = new{x=x2,y=y2,z=z2}, point3 = new{x=x3,y=y3,z=z3} };
        }

        case "createPlaneOnSurface":
        {
            var doc = RequireActiveModel();
            var faceName = GetString(input, "faceName", "");
            var fnx = GetDouble(input, "faceNormalX", 0);
            var fny = GetDouble(input, "faceNormalY", 0);
            var fnz = GetDouble(input, "faceNormalZ", 0);
            var referencePlane = GetString(input, "referencePlane", "Right Plane");
            var planeName = GetString(input, "planeName", "");

            if (string.IsNullOrWhiteSpace(faceName))
                throw new Exception("createPlaneOnSurface: faceName is required — call getFaces first");

            var part = doc as PartDoc;
            if (part == null) throw new Exception("createPlaneOnSurface: requires an active part");

            doc.ClearSelection2(true);

            // Find and select the curved face with mark 0
            object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
            if (!(vBodies is object[] bodies) || bodies.Length == 0)
                throw new Exception("createPlaneOnSurface: no solid bodies found");

            Face2 targetFace = null;
            double bestScore = -2;
            foreach (var bObj in bodies)
            {
                if (!(bObj is Body2 body)) continue;
                object vFaces = body.GetFaces();
                if (!(vFaces is object[] faces)) continue;
                foreach (var fObj in faces)
                {
                    if (!(fObj is Face2 face)) continue;
                    var feat = face.GetFeature() as Feature;
                    if (feat == null || !string.Equals(feat.Name, faceName, StringComparison.OrdinalIgnoreCase)) continue;
                    double[] n = face.Normal as double[];
                    if (n == null || n.Length < 3) continue;
                    double dot = n[0]*fnx + n[1]*fny + n[2]*fnz;
                    if (dot > bestScore) { bestScore = dot; targetFace = face; }
                }
            }

            // For curved faces (normalX/Y/Z = 0), just take the first matching face
            if (targetFace == null)
            {
                foreach (var bObj in bodies)
                {
                    if (!(bObj is Body2 body)) continue;
                    object vFaces = body.GetFaces();
                    if (!(vFaces is object[] faces)) continue;
                    foreach (var fObj in faces)
                    {
                        if (!(fObj is Face2 face)) continue;
                        var feat = face.GetFeature() as Feature;
                        if (feat != null && string.Equals(feat.Name, faceName, StringComparison.OrdinalIgnoreCase))
                        { targetFace = face; break; }
                    }
                    if (targetFace != null) break;
                }
            }

            if (targetFace == null)
                throw new Exception($"createPlaneOnSurface: could not find face on feature '{faceName}'");

            var selMgr = (SelectionMgr)doc.SelectionManager;
            var sdFace = selMgr.CreateSelectData();
            sdFace.Mark = 0;
            ((dynamic)targetFace).Select4(false, sdFace);

            // Select reference plane with mark 1
            var ext = (ModelDocExtension)doc.Extension;
            bool planeSelected = ext.SelectByID2(referencePlane, "PLANE", 0, 0, 0, true, 1, null, 0);
            if (!planeSelected)
                throw new Exception($"createPlaneOnSurface: could not find reference plane '{referencePlane}'");

            var fm = (FeatureManager)doc.FeatureManager;
            var plane = fm.InsertRefPlane(32, 0, 2, 0, 0, 0) as Feature;
            if (plane == null)
                throw new Exception("createPlaneOnSurface: failed to create tangent plane — ensure the face is curved (cylindrical or spherical)");

            if (!string.IsNullOrWhiteSpace(planeName))
                plane.Name = planeName;

            doc.ClearSelection2(true);
            return new { created = plane.Name, faceName, referencePlane };
        }

        case "createRefAxis":
        {
            var doc = RequireActiveModel();
            var type = GetString(input, "type", "").ToLowerInvariant();
            var faceName = GetString(input, "faceName", "");
            var entity1 = GetString(input, "entity1", "");
            var entity2 = GetString(input, "entity2", "");
            var edgeIndex = GetInt(input, "edgeIndex", -1);
            var axisName = GetString(input, "axisName", "");

            var part = doc as PartDoc;
            if (part == null) throw new Exception("createRefAxis: requires an active part");

            doc.ClearSelection2(true);
            var ext = (ModelDocExtension)doc.Extension;
            var selMgr = (SelectionMgr)doc.SelectionManager;

            switch (type)
            {
                case "cylindricalface":
                {
                    object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
                    if (!(vBodies is object[] bodies) || bodies.Length == 0)
                        throw new Exception("createRefAxis: no solid bodies found");
                    Face2 targetFace = null;
                    foreach (var bObj in bodies)
                    {
                        if (!(bObj is Body2 body)) continue;
                        object vFaces = body.GetFaces();
                        if (!(vFaces is object[] faces)) continue;
                        foreach (var fObj in faces)
                        {
                            if (!(fObj is Face2 face)) continue;
                            var faceFeat = face.GetFeature() as Feature;
                            if (faceFeat == null || !string.Equals(faceFeat.Name, faceName, StringComparison.OrdinalIgnoreCase)) continue;
                            double[] n = face.Normal as double[];
                            if (n != null && Math.Abs(n[0]) < 0.001 && Math.Abs(n[1]) < 0.001 && Math.Abs(n[2]) < 0.001)
                            { targetFace = face; break; }
                        }
                        if (targetFace != null) break;
                    }
                    if (targetFace == null)
                        throw new Exception($"createRefAxis: could not find cylindrical face on feature '{faceName}'");
                    var sd = selMgr.CreateSelectData();
                    sd.Mark = 0;
                    ((dynamic)targetFace).Select4(false, sd);
                    break;
                }
                case "twoplanes":
                {
                    if (string.IsNullOrWhiteSpace(entity1) || string.IsNullOrWhiteSpace(entity2))
                        throw new Exception("createRefAxis: entity1 and entity2 (plane names) are required for type 'twoPlanes'");
                    bool s1 = ext.SelectByID2(entity1, "PLANE", 0, 0, 0, false, 0, null, 0);
                    if (!s1) throw new Exception($"createRefAxis: could not find plane '{entity1}'");
                    bool s2 = ext.SelectByID2(entity2, "PLANE", 0, 0, 0, true, 0, null, 0);
                    if (!s2) throw new Exception($"createRefAxis: could not find plane '{entity2}'");
                    break;
                }
                case "edge":
                {
                    if (edgeIndex < 0)
                        throw new Exception("createRefAxis: edgeIndex is required for type 'edge' — call getEdges first");
                    object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
                    if (!(vBodies is object[] bodies) || bodies.Length == 0)
                        throw new Exception("createRefAxis: no solid bodies found");
                    var body = (Body2)bodies[0];
                    object vEdges = body.GetEdges();
                    if (!(vEdges is object[] edges))
                        throw new Exception("createRefAxis: no edges found");
                    if (edgeIndex >= edges.Length)
                        throw new Exception($"createRefAxis: edgeIndex {edgeIndex} out of range (0-{edges.Length - 1})");
                    var edge = edges[edgeIndex] as Edge;
                    if (edge == null) throw new Exception("createRefAxis: could not get edge object");
                    var sd = selMgr.CreateSelectData();
                    sd.Mark = 0;
                    ((dynamic)edge).Select4(false, sd);
                    break;
                }
                case "twopoints":
                {
                    if (!input.TryGetProperty("point1", out var pt1El) || !input.TryGetProperty("point2", out var pt2El))
                        throw new Exception("createRefAxis: point1 and point2 are required for type 'twoPoints'");
                    double px1 = GetDouble(pt1El, "x", 0), py1 = GetDouble(pt1El, "y", 0), pz1 = GetDouble(pt1El, "z", 0);
                    double px2 = GetDouble(pt2El, "x", 0), py2 = GetDouble(pt2El, "y", 0), pz2 = GetDouble(pt2El, "z", 0);

                    object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
                    if (!(vBodies is object[] bodies) || bodies.Length == 0)
                        throw new Exception("createRefAxis: no solid bodies found");

                    Vertex FindNearest(double px, double py, double pz)
                    {
                        Vertex best = null; double bestDist = double.MaxValue;
                        foreach (var bObj in bodies)
                        {
                            if (!(bObj is Body2 b)) continue;
                            object vv = b.GetVertices();
                            if (!(vv is object[] verts)) continue;
                            foreach (var vObj in verts)
                            {
                                if (!(vObj is Vertex v)) continue;
                                double[] pt = v.GetPoint() as double[];
                                if (pt == null || pt.Length < 3) continue;
                                double d = Math.Sqrt(Math.Pow(pt[0]-px,2)+Math.Pow(pt[1]-py,2)+Math.Pow(pt[2]-pz,2));
                                if (d < bestDist) { bestDist = d; best = v; }
                            }
                        }
                        return best;
                    }

                    var v1 = FindNearest(px1, py1, pz1);
                    var v2 = FindNearest(px2, py2, pz2);
                    if (v1 == null || v2 == null)
                        throw new Exception("createRefAxis: could not find vertices near the specified points");

                    var sd1 = selMgr.CreateSelectData(); sd1.Mark = 0;
                    ((dynamic)v1).Select4(false, sd1);
                    var sd2 = selMgr.CreateSelectData(); sd2.Mark = 0;
                    ((dynamic)v2).Select4(true, sd2);
                    break;
                }
                default:
                    throw new Exception($"createRefAxis: unknown type '{type}' — use 'cylindricalFace', 'twoPlanes', 'edge', or 'twoPoints'");
            }

            bool axisCreated = doc.InsertAxis2(true);
            if (!axisCreated)
                throw new Exception("createRefAxis: failed to create axis — check that the selected geometry is valid for the chosen type");

            // Get the last created axis feature name
            string axisFeatureName = "";
            var feat = doc.FirstFeature() as Feature;
            while (feat != null)
            {
                if (feat.GetTypeName2() == "RefAxis")
                    axisFeatureName = feat.Name;
                feat = feat.GetNextFeature() as Feature;
            }

            if (!string.IsNullOrWhiteSpace(axisName) && !string.IsNullOrWhiteSpace(axisFeatureName))
            {
                var axFeat = doc.FirstFeature() as Feature;
                while (axFeat != null)
                {
                    if (axFeat.Name == axisFeatureName)
                    { axFeat.Name = axisName; axisFeatureName = axisName; break; }
                    axFeat = axFeat.GetNextFeature() as Feature;
                }
            }

            doc.ClearSelection2(true);
            return new { created = axisFeatureName, type };
        }

        case "createCoordinateSystem":
        {
            var doc = RequireActiveModel();
            var originX = GetDouble(input, "originX", 0);
            var originY = GetDouble(input, "originY", 0);
            var originZ = GetDouble(input, "originZ", 0);
            var csName = GetString(input, "coordinateSystemName", "");

            var part = doc as PartDoc;
            if (part == null) throw new Exception("createCoordinateSystem: requires an active part");

            doc.ClearSelection2(true);

            // Find nearest vertex to origin point and select with mark 1
            object vBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true);
            if (!(vBodies is object[] bodies) || bodies.Length == 0)
                throw new Exception("createCoordinateSystem: no solid bodies found");

            Vertex bestVertex = null;
            double bestDist = double.MaxValue;
            foreach (var bObj in bodies)
            {
                if (!(bObj is Body2 body)) continue;
                object vv = body.GetVertices();
                if (!(vv is object[] verts)) continue;
                foreach (var vObj in verts)
                {
                    if (!(vObj is Vertex v)) continue;
                    double[] pt = v.GetPoint() as double[];
                    if (pt == null || pt.Length < 3) continue;
                    double d = Math.Sqrt(
                        Math.Pow(pt[0] - originX, 2) +
                        Math.Pow(pt[1] - originY, 2) +
                        Math.Pow(pt[2] - originZ, 2));
                    if (d < bestDist) { bestDist = d; bestVertex = v; }
                }
            }

            if (bestVertex == null)
                throw new Exception("createCoordinateSystem: could not find a vertex near the specified origin point");

            var selMgr = (SelectionMgr)doc.SelectionManager;
            var sd = selMgr.CreateSelectData();
            sd.Mark = 1;
            ((dynamic)bestVertex).Select4(false, sd);

            bool created = doc.InsertCoordinateSystem(false, false, false);
            if (!created)
                throw new Exception("createCoordinateSystem: failed to create coordinate system");

            // Get the last created coordinate system feature name
            string csFeatureName = "";
            var feat = doc.FirstFeature() as Feature;
            while (feat != null)
            {
                if (feat.GetTypeName2() == "CoordSys")
                    csFeatureName = feat.Name;
                feat = feat.GetNextFeature() as Feature;
            }

            if (!string.IsNullOrWhiteSpace(csName) && !string.IsNullOrWhiteSpace(csFeatureName))
            {
                var csFeat = doc.FirstFeature() as Feature;
                while (csFeat != null)
                {
                    if (csFeat.Name == csFeatureName)
                    { csFeat.Name = csName; csFeatureName = csName; break; }
                    csFeat = csFeat.GetNextFeature() as Feature;
                }
            }

            doc.ClearSelection2(true);
            return new { created = csFeatureName, originX, originY, originZ };
        }

        case "listReferencePlanes":
        {
            var doc = RequireActiveModel();
            var planes = new List<object>();
            
            var defaults = new[] { "Front Plane", "Top Plane", "Right Plane" };
            foreach (var d in defaults)
                planes.Add(new { name = d, type = "default" });

            var feat = doc.FirstFeature() as Feature;
            while (feat != null)
            {
                string typeName = feat.GetTypeName2();
                if (typeName == "RefPlane" && !defaults.Contains(feat.Name))
                    planes.Add(new { name = feat.Name, type = "reference" });
                feat = feat.GetNextFeature() as Feature;
            }
            return new { planeCount = planes.Count, planes };
        }

        case "listReferenceAxes":
        {
            var doc = RequireActiveModel();
            var axes = new List<object>();
            var feat = doc.FirstFeature() as Feature;
            while (feat != null)
            {
                string typeName = feat.GetTypeName2();
                if (typeName == "RefAxis")
                    axes.Add(new { name = feat.Name, type = "reference" });
                feat = feat.GetNextFeature() as Feature;
            }
            return new { axisCount = axes.Count, axes };
        }

        default:
            return new { _notImplemented = true, command };
        }
    }

    private static void EnsureSketchSelected(ModelDoc2 doc)
    {
        var selMgr = (SelectionMgr)doc.SelectionManager;
        int selCount = selMgr.GetSelectedObjectCount2((int)swSelectOption_e.swSelectOptionDefault);
        bool hasSketchSelected = false;
        for (int i = 1; i <= selCount; i++)
        {
            int t = selMgr.GetSelectedObjectType3(i, -1);
            if (t == (int)swSelectType_e.swSelSKETCHES || t == (int)swSelectType_e.swSelEXTSKETCHSEGS)
            {
                hasSketchSelected = true;
                break;
            }
        }
        if (!hasSketchSelected)
        {
            var sketchName = GetLastSketchName(doc);
            if (!string.IsNullOrWhiteSpace(sketchName))
                SelectSketchByName(doc, sketchName);
        }
    }

    // ─── Helper: Map relation type string to SW constraint string ────────────

    private static string MapRelationType(string relationType)
    {
        switch (relationType.Trim().ToLowerInvariant())
        {
            case "horizontal": return "SHORIZONTAL";
            case "vertical": return "SVERTICAL";
            case "parallel": return "SPARALLEL";
            case "perpendicular": return "SPERPENDICULAR";
            case "coincident": return "SCOINCIDENT";
            case "tangent": return "STANGENT";
            case "concentric": return "SCONCENTRIC";
            case "equal": return "SEQUAL";
            case "symmetric": return "SSYMMETRIC";
            case "midpoint": return "SMIDPOINT";
            case "collinear": return "SCOLLINEAR";
            case "fix": return "SFIX";
            case "pierce": return "SPIERCE";
            default: return relationType.ToUpperInvariant();
        }
    }

    // ─── Main loop ───────────────────────────────────────────────────────────

    private static async Task Main(string[] args)
    {
        await Connect();

        string line;
        while ((line = Console.ReadLine()) != null)
        {
            RunnerRequest req = null;
            try
            {
                req = JsonSerializer.Deserialize<RunnerRequest>(line,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch (Exception ex)
            {
                Console.WriteLine(JsonSerializer.Serialize(new
                    { ok = false, error = "parse_error", message = ex.Message }));
                Console.Out.Flush();
                continue;
            }

            if (req == null || string.IsNullOrWhiteSpace(req.command))
            {
                Console.WriteLine(JsonSerializer.Serialize(new { ok = false, error = "missing_command" }));
                Console.Out.Flush();
                continue;
            }

            try
            {
                var inputEl = InputObj(req);
                var data = Dispatch(req.command, inputEl);
                if (data != null && data.GetType().GetProperty("_notImplemented") != null)
                {
                    Console.WriteLine(JsonSerializer.Serialize(new
                        { ok = false, error = "not_implemented", command = req.command }));
                }
                else
                {
                    Console.WriteLine(JsonSerializer.Serialize(new
                        { ok = true, command = req.command, data }));
                }
            }
            catch (Exception ex)
            {
                if (ex.Message.Contains("RPC") || ex.Message.Contains("unavailable") ||
                    ex.Message.Contains("0x800706BA"))
                {
                    await Connect();
                    try
                    {
                        var inputEl = InputObj(req);
                        var data = Dispatch(req.command, inputEl);
                        if (data != null && data.GetType().GetProperty("_notImplemented") != null)
                        {
                            Console.WriteLine(JsonSerializer.Serialize(new
                                { ok = false, error = "not_implemented", command = req.command }));
                        }
                        else
                        {
                            Console.WriteLine(JsonSerializer.Serialize(new
                                { ok = true, command = req.command, data }));
                        }
                    }
                    catch (Exception ex2)
                    {
                        Console.WriteLine(JsonSerializer.Serialize(new
                            { ok = false, error = "solidworks_error", message = ex2.Message }));
                    }
                }
                else
                {
                    Console.WriteLine(JsonSerializer.Serialize(new
                        { ok = false, error = "solidworks_error", message = ex.Message }));
                }
            }

            Console.Out.Flush();
        }
    }
}