using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;

class MethodParam
{
  public string Name { get; set; }
  public string Type { get; set; }
}

class MethodSig
{
  public string ReturnType { get; set; }
  public List<MethodParam> Parameters { get; set; }
}

class Program
{
  static void Main(string[] args)
  {
    var outputPath = args.Length > 0 ? args[0] : "solidworks-enums.json";
    var swDir = FindSolidWorksDirectory();
    if (swDir == null)
    {
      Console.Error.WriteLine("SolidWorks installation not found");
      Environment.Exit(1);
      return;
    }
    Console.WriteLine($"Found SolidWorks at: {swDir}");
    var dllNames = new[]
    {
      "SolidWorks.Interop.sldworks.dll",
      "SolidWorks.Interop.swconst.dll",
      "SolidWorks.Interop.swpublished.dll"
    };
    var enums = new Dictionary<string, Dictionary<string, int>>();
    var methods = new Dictionary<string, Dictionary<string, List<MethodSig>>>();
    var solidworksVersion = "unknown";
    foreach (var dllName in dllNames)
    {
      var dllPath = Path.Combine(swDir, dllName);
      if (!File.Exists(dllPath))
      {
        Console.WriteLine($"Warning: {dllName} not found, skipping");
        continue;
      }
      Console.WriteLine($"Processing {dllName}");
      var assembly = Assembly.LoadFrom(dllPath);
      if (dllName == "SolidWorks.Interop.sldworks.dll")
      {
        solidworksVersion = assembly.GetName().Version?.ToString() ?? "unknown";
      }
      foreach (var type in assembly.GetTypes())
      {
        if (type.IsEnum)
        {
          var values = new Dictionary<string, int>();
          foreach (var name in Enum.GetNames(type))
          {
            try
            {
              values[name] = Convert.ToInt32(Enum.Parse(type, name));
            }
            catch
            {
            }
          }
          enums[type.Name] = values;
        }
        if (type.IsInterface)
        {
          var typeMethods = new Dictionary<string, List<MethodSig>>();
          foreach (var method in type.GetMethods())
          {
            if (method.Name.StartsWith("get_") || method.Name.StartsWith("set_"))
            {
              continue;
            }
            var parameters = new List<MethodParam>();
            foreach (var param in method.GetParameters())
            {
              parameters.Add(new MethodParam { Name = param.Name, Type = param.ParameterType.Name });
            }
            var sig = new MethodSig { ReturnType = method.ReturnType.Name, Parameters = parameters };
            if (!typeMethods.ContainsKey(method.Name))
            {
              typeMethods[method.Name] = new List<MethodSig>();
            }
            typeMethods[method.Name].Add(sig);
          }
          if (typeMethods.Count > 0)
          {
            methods[type.Name] = typeMethods;
          }
        }
      }
    }
    var result = new
    {
      solidworksVersion,
      generatedAt = DateTime.UtcNow.ToString("o"),
      enums,
      methods
    };
    var json = JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    File.WriteAllText(outputPath, json);
    Console.WriteLine($"Done. Written {enums.Count} enums and {methods.Count} interfaces to {outputPath}");
  }

  static string FindSolidWorksDirectory()
  {
    var corpDir = @"C:\Program Files\SOLIDWORKS Corp";
    if (!Directory.Exists(corpDir))
    {
      return null;
    }
    var direct = Path.Combine(corpDir, "SOLIDWORKS");
    if (Directory.Exists(direct))
    {
      return direct;
    }
    foreach (var dir in Directory.GetDirectories(corpDir, "SOLIDWORKS *"))
    {
      return dir;
    }
    return null;
  }
}