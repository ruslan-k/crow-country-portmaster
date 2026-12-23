using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class CrowPatcher
{
    static void MakeVoidNoOp(MethodDefinition m)
    {
        m.Body.ExceptionHandlers.Clear();
        m.Body.Variables.Clear();
        var il = m.Body.GetILProcessor();
        il.Body.Instructions.Clear();
        il.Append(il.Create(OpCodes.Ret));
    }

    static void MakeReturnFalse(MethodDefinition m)
    {
        m.Body.ExceptionHandlers.Clear();
        m.Body.Variables.Clear();
        var il = m.Body.GetILProcessor();
        il.Body.Instructions.Clear();
        il.Append(il.Create(OpCodes.Ldc_I4_0));
        il.Append(il.Create(OpCodes.Ret));
    }

    static void MakeReturnResolvedFalsePromise(MethodDefinition m, MethodReference resolvedBoolRef)
    {
        m.Body.ExceptionHandlers.Clear();
        m.Body.Variables.Clear();
        var il = m.Body.GetILProcessor();
        il.Body.Instructions.Clear();
        il.Append(il.Create(OpCodes.Ldc_I4_0));
        il.Append(il.Create(OpCodes.Call, resolvedBoolRef));
        il.Append(il.Create(OpCodes.Ret));
    }

    static void MakeFsmFinish(MethodDefinition m, MethodReference finishRef)
    {
        m.Body.ExceptionHandlers.Clear();
        m.Body.Variables.Clear();
        var il = m.Body.GetILProcessor();
        il.Body.Instructions.Clear();
        il.Append(il.Create(OpCodes.Ldarg_0));
        il.Append(il.Create(OpCodes.Call, finishRef));
        il.Append(il.Create(OpCodes.Ret));
    }

    static void PatchAssemblyCSharp(string inPath, string outPath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(inPath))!;
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(dir);
        using var asm = AssemblyDefinition.ReadAssembly(inPath, new ReaderParameters { AssemblyResolver = resolver });
        var mod = asm.MainModule;
        int patched = 0;

        // Find Promise<bool>.Resolved(bool) reference from existing IL in GOGAPI or SteamworksAPI
        MethodReference resolvedBoolRef = null;
        MethodReference fsmFinishRef = null;

        var gog = mod.GetType("com.sfbgames.general.apis.GOGAPI");
        if (gog != null)
        {
            foreach (var m in gog.Methods.Where(x => x.HasBody))
            {
                foreach (var ins in m.Body.Instructions)
                {
                    if (ins.Operand is MethodReference mr &&
                        mr.FullName.Contains("Promise`1<System.Boolean>::Resolved"))
                    {
                        resolvedBoolRef = mr;
                        break;
                    }
                }
                if (resolvedBoolRef != null) break;
            }
        }

        var pmFs = mod.GetType("com.sfbgames.playmaker.PMFullscreen");
        if (pmFs != null)
        {
            var onEnter = pmFs.Methods.FirstOrDefault(m => m.Name == "OnEnter" && m.HasBody);
            if (onEnter != null)
            {
                foreach (var ins in onEnter.Body.Instructions)
                {
                    if (ins.Operand is MethodReference mr && mr.Name == "Finish" && mr.DeclaringType.Name == "FsmStateAction")
                    {
                        fsmFinishRef = mr;
                        break;
                    }
                }
            }
        }

        // 1. Neutralize GOGAPI (offline without GalaxyCSharpGlue.dll)
        if (gog != null)
        {
            if (resolvedBoolRef == null)
                throw new Exception("Could not find Promise<bool>.Resolved reference in GOGAPI");

            foreach (var m in gog.Methods.Where(x => x.HasBody))
            {
                switch (m.Name)
                {
                    case "Update":
                    case "OnApplicationQuit":
                        MakeVoidNoOp(m);
                        patched++;
                        Console.WriteLine($"  [GOG] no-op {gog.FullName}::{m.Name}");
                        break;
                    case "LogIn":
                    case "LoadAchievements":
                    case "SubmitAchievement":
                    case "ShowAchievements":
                    case "ClearAchievement":
                        MakeReturnResolvedFalsePromise(m, resolvedBoolRef);
                        patched++;
                        Console.WriteLine($"  [GOG] resolved(false) {gog.FullName}::{m.Name}");
                        break;
                }
            }
        }

        // 2. Neutralize SteamworksAPI (offline without steam_api64.dll)
        var steam = mod.GetType("com.sfbgames.general.apis.SteamworksAPI");
        if (steam != null && resolvedBoolRef != null)
        {
            foreach (var m in steam.Methods.Where(x => x.HasBody))
            {
                if (m.Name == ".ctor")
                {
                    var baseCtor = m.Body.Instructions
                        .Select(i => i.Operand as MethodReference)
                        .FirstOrDefault(mr => mr != null && mr.Name == ".ctor" && mr.DeclaringType.Name == "AbstractAPI");
                    if (baseCtor != null)
                    {
                        m.Body.ExceptionHandlers.Clear();
                        m.Body.Variables.Clear();
                        var il = m.Body.GetILProcessor();
                        il.Body.Instructions.Clear();
                        il.Append(il.Create(OpCodes.Ldarg_0));
                        il.Append(il.Create(OpCodes.Call, baseCtor));
                        il.Append(il.Create(OpCodes.Ret));
                        patched++;
                        Console.WriteLine($"  [Steam] stubbed {steam.FullName}::.ctor");
                    }
                }
                else if (m.Name == "IsLoggedIn" || m.Name == "IsAchievementComplete")
                {
                    MakeReturnFalse(m);
                    patched++;
                    Console.WriteLine($"  [Steam] false {steam.FullName}::{m.Name}");
                }
                else if (m.Name == "LogIn" || m.Name == "LoadAchievements" ||
                         m.Name == "SubmitAchievement" || m.Name == "ShowAchievements" ||
                         m.Name == "ClearAchievement")
                {
                    MakeReturnResolvedFalsePromise(m, resolvedBoolRef);
                    patched++;
                    Console.WriteLine($"  [Steam] resolved(false) {steam.FullName}::{m.Name}");
                }
                else if (m.Name == "ShowStorePage")
                {
                    MakeVoidNoOp(m);
                    patched++;
                    Console.WriteLine($"  [Steam] no-op {steam.FullName}::{m.Name}");
                }
            }
        }

        // 3. Neutralize desktop Screen.SetResolution / fullscreen switches
        if (pmFs != null)
        {
            foreach (var m in pmFs.Methods.Where(x => x.HasBody))
            {
                if (m.Name == "OnEnter" && fsmFinishRef != null)
                {
                    MakeFsmFinish(m, fsmFinishRef);
                    patched++;
                    Console.WriteLine($"  [Res] Finish() {pmFs.FullName}::OnEnter");
                }
                else if (m.Name == "SetResolution" || m.Name == "UpdateResolution")
                {
                    MakeVoidNoOp(m);
                    patched++;
                    Console.WriteLine($"  [Res] no-op {pmFs.FullName}::{m.Name}");
                }
            }
        }

        var resMgr = mod.GetType("com.sfbgames.general.resolution.ResolutionManager");
        if (resMgr != null)
        {
            var setRes = resMgr.Methods.FirstOrDefault(m => m.Name == "SetResToTarget" && m.HasBody);
            if (setRes != null)
            {
                MakeVoidNoOp(setRes);
                patched++;
                Console.WriteLine($"  [Res] no-op {resMgr.FullName}::SetResToTarget");
            }
        }

        var pmSetRes = mod.GetType("HutongGames.PlayMaker.Actions.SetScreenResolution");
        if (pmSetRes != null && fsmFinishRef != null)
        {
            var onEnter = pmSetRes.Methods.FirstOrDefault(m => m.Name == "OnEnter" && m.HasBody);
            if (onEnter != null)
            {
                MakeFsmFinish(onEnter, fsmFinishRef);
                patched++;
                Console.WriteLine($"  [Res] Finish() {pmSetRes.FullName}::OnEnter");
            }
        }

        // 4. Optimize & fix CrowCountryCamEffect for mobile GLES3 GPUs (Mali-G52):
        //    - Intermediate 3D/CRT render targets (camRenderTexture1, texB, texC) are immediately
        //      downscaled to 550x400 and then 416x234; running them at 624x351 (still 1.5x supersampled
        //      over the 416x234 final image) cuts 3D + CRT fragment fill-rate by 4x with identical look.
        //    - Allocate a 24-bit depth buffer (depth=24 instead of depth=0) on camRenderTexture1 &
        //      camRenderTexture2, and raise the 15m telephoto gameplay camera's nearClipPlane from 0.1
        //      to 1.0 (only when fov <= 15 && far <= 30) so non-reversed GLES3 depth has sub-millimeter
        //      precision and never Z-fights on 6mm-spaced diorama walls/black masks.
        //    - Enable SFB Games' built-in Nintendo Switch shader fast path (_switch = 1.0), which
        //      folds chromatic aberration into CC03 and skips 11 redundant _BlurTex taps in CC04.
        var camFx = mod.GetType("com.sfbgames.crowcountry.CrowCountryCamEffect");
        if (camFx != null)
        {
            var awake = camFx.Methods.FirstOrDefault(m => m.Name == "Awake" && m.HasBody);
            if (awake != null)
            {
                int rtScaled = 0;
                int rtDepthFixed = 0;
                bool switchEnabled = false;
                bool nearClipFixed = false;
                var instrs = awake.Body.Instructions;
                for (int i = 0; i < instrs.Count; i++)
                {
                    var ins = instrs[i];
                    if (ins.OpCode == OpCodes.Ldc_I4 && ins.Operand is int v)
                    {
                        if (v == 1248 && i + 1 < instrs.Count &&
                            instrs[i + 1].OpCode == OpCodes.Ldc_I4 &&
                            instrs[i + 1].Operand is int v2 && v2 == 702)
                        {
                            ins.Operand = 624;
                            instrs[i + 1].Operand = 351;
                            rtScaled++;
                        }
                    }
                    else if (ins.OpCode == OpCodes.Stfld && ins.Operand is FieldReference fr &&
                             (fr.Name == "camRenderTexture1" || fr.Name == "camRenderTexture2") &&
                             i >= 4 && instrs[i - 4].OpCode == OpCodes.Ldc_I4_0)
                    {
                        instrs[i - 4].OpCode = OpCodes.Ldc_I4_S;
                        instrs[i - 4].Operand = (sbyte)24;
                        rtDepthFixed++;
                    }
                    else if (ins.OpCode == OpCodes.Ldstr && (ins.Operand as string) == "_switch")
                    {
                        for (int j = i + 1; j < Math.Min(i + 8, instrs.Count); j++)
                        {
                            if (instrs[j].OpCode == OpCodes.Ldc_R4 && instrs[j].Operand is float f && f == 0f)
                            {
                                instrs[j].Operand = 1f;
                                switchEnabled = true;
                                break;
                            }
                        }
                    }
                }

                // Raise nearClipPlane from 0.1 -> 1.0 on the 15m telephoto gameplay camera
                var camField = camFx.Fields.FirstOrDefault(f => f.Name == "camera");
                var coreRef = mod.AssemblyReferences.FirstOrDefault(r => r.Name == "UnityEngine.CoreModule");
                if (camField != null && coreRef != null)
                {
                    var coreAsm = resolver.Resolve(coreRef);
                    var camType = coreAsm.MainModule.GetType("UnityEngine.Camera");
                    var objType = coreAsm.MainModule.GetType("UnityEngine.Object");
                    var getNear = camType?.Methods.FirstOrDefault(m => m.Name == "get_nearClipPlane");
                    var setNear = camType?.Methods.FirstOrDefault(m => m.Name == "set_nearClipPlane");
                    var getFar = camType?.Methods.FirstOrDefault(m => m.Name == "get_farClipPlane");
                    var getFov = camType?.Methods.FirstOrDefault(m => m.Name == "get_fieldOfView");
                    var opIneq = objType?.Methods.FirstOrDefault(m => m.Name == "op_Inequality" && m.Parameters.Count == 2);
                    var retIns = instrs.LastOrDefault(x => x.OpCode == OpCodes.Ret);
                    if (getNear != null && setNear != null && getFar != null && getFov != null && opIneq != null && retIns != null)
                    {
                        var il = awake.Body.GetILProcessor();
                        // if (this.camera != null && near < 1.0f && fov <= 15.0f && far <= 30.0f) near = 1.0f;
                        il.InsertBefore(retIns, il.Create(OpCodes.Ldarg_0));
                        il.InsertBefore(retIns, il.Create(OpCodes.Ldfld, camField));
                        il.InsertBefore(retIns, il.Create(OpCodes.Ldnull));
                        il.InsertBefore(retIns, il.Create(OpCodes.Call, mod.ImportReference(opIneq)));
                        il.InsertBefore(retIns, il.Create(OpCodes.Brfalse, retIns));

                        il.InsertBefore(retIns, il.Create(OpCodes.Ldarg_0));
                        il.InsertBefore(retIns, il.Create(OpCodes.Ldfld, camField));
                        il.InsertBefore(retIns, il.Create(OpCodes.Callvirt, mod.ImportReference(getNear)));
                        il.InsertBefore(retIns, il.Create(OpCodes.Ldc_R4, 1.0f));
                        il.InsertBefore(retIns, il.Create(OpCodes.Bge_Un, retIns));

                        il.InsertBefore(retIns, il.Create(OpCodes.Ldarg_0));
                        il.InsertBefore(retIns, il.Create(OpCodes.Ldfld, camField));
                        il.InsertBefore(retIns, il.Create(OpCodes.Callvirt, mod.ImportReference(getFov)));
                        il.InsertBefore(retIns, il.Create(OpCodes.Ldc_R4, 15.0f));
                        il.InsertBefore(retIns, il.Create(OpCodes.Bgt_Un, retIns));

                        il.InsertBefore(retIns, il.Create(OpCodes.Ldarg_0));
                        il.InsertBefore(retIns, il.Create(OpCodes.Ldfld, camField));
                        il.InsertBefore(retIns, il.Create(OpCodes.Callvirt, mod.ImportReference(getFar)));
                        il.InsertBefore(retIns, il.Create(OpCodes.Ldc_R4, 30.0f));
                        il.InsertBefore(retIns, il.Create(OpCodes.Bgt_Un, retIns));

                        il.InsertBefore(retIns, il.Create(OpCodes.Ldarg_0));
                        il.InsertBefore(retIns, il.Create(OpCodes.Ldfld, camField));
                        il.InsertBefore(retIns, il.Create(OpCodes.Ldc_R4, 1.0f));
                        il.InsertBefore(retIns, il.Create(OpCodes.Callvirt, mod.ImportReference(setNear)));
                        nearClipFixed = true;
                    }
                }

                if (rtScaled > 0 || rtDepthFixed > 0 || switchEnabled || nearClipFixed)
                {
                    patched++;
                    Console.WriteLine($"  [Perf/Depth] {camFx.FullName}::Awake: scaled {rtScaled} RT(s) 1248x702->624x351, depth24={rtDepthFixed}, nearClip1={nearClipFixed}, _switch={switchEnabled}");
                }
            }

            // 5. Hook CrowRuntime.CrowPortOptimizer.OnCameraStart(this) into CrowCountryCamEffect::Start()
            //    (safe runtime static batching of uncombined decorative meshes + shadow quality/distance tuning)
            string runtimeDll = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(outPath))!, "CrowRuntime.dll");
            if (!File.Exists(runtimeDll))
                runtimeDll = Path.Combine(dir, "CrowRuntime.dll");
            if (File.Exists(runtimeDll))
            {
                using var rtAsm = AssemblyDefinition.ReadAssembly(runtimeDll, new ReaderParameters { AssemblyResolver = resolver });
                var optType = rtAsm.MainModule.GetType("CrowRuntime.CrowPortOptimizer");
                var onCamStart = optType?.Methods.FirstOrDefault(m => m.Name == "OnCameraStart" && m.Parameters.Count == 1);
                if (onCamStart != null)
                {
                    var onCamStartRef = mod.ImportReference(onCamStart);
                    var startMethod = camFx.Methods.FirstOrDefault(m => m.Name == "Start" && m.Parameters.Count == 0);
                    if (startMethod == null)
                    {
                        startMethod = new MethodDefinition(
                            "Start",
                            MethodAttributes.Private | MethodAttributes.HideBySig,
                            mod.TypeSystem.Void);
                        var il = startMethod.Body.GetILProcessor();
                        il.Append(il.Create(OpCodes.Ldarg_0));
                        il.Append(il.Create(OpCodes.Call, onCamStartRef));
                        il.Append(il.Create(OpCodes.Ret));
                        camFx.Methods.Add(startMethod);
                    }
                    else if (startMethod.HasBody)
                    {
                        var il = startMethod.Body.GetILProcessor();
                        var first = startMethod.Body.Instructions[0];
                        il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
                        il.InsertBefore(first, il.Create(OpCodes.Call, onCamStartRef));
                    }
                    patched++;
                    Console.WriteLine($"  [RuntimeOpt] Hooked {camFx.FullName}::Start -> CrowRuntime.CrowPortOptimizer::OnCameraStart");
                }
            }
        }

        asm.Write(outPath);
        Console.WriteLine($"CrowPatcher: wrote {outPath} ({patched} methods patched)");
    }

    static void PatchFirstpass(string inPath, string outPath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(inPath))!;
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(dir);
        using var asm = AssemblyDefinition.ReadAssembly(inPath, new ReaderParameters { AssemblyResolver = resolver });
        var mod = asm.MainModule;
        int patched = 0;

        var gm = mod.GetType("GogGalaxyManager");
        if (gm != null)
        {
            foreach (var m in gm.Methods.Where(x => x.HasBody))
            {
                if (m.Name == "Awake" || m.Name == "Update" || m.Name == "OnDestroy")
                {
                    MakeVoidNoOp(m);
                    patched++;
                    Console.WriteLine($"  [GOG-fp] no-op {gm.FullName}::{m.Name}");
                }
                else if (m.Name == "IsInitialized")
                {
                    MakeReturnFalse(m);
                    patched++;
                    Console.WriteLine($"  [GOG-fp] false {gm.FullName}::{m.Name}");
                }
            }
        }

        asm.Write(outPath);
        Console.WriteLine($"CrowPatcher: wrote {outPath} ({patched} methods patched)");
    }

    static int Main(string[] args)
    {
        if (args.Length != 3 || (args[0] != "--main" && args[0] != "--firstpass"))
        {
            Console.Error.WriteLine("Usage: CrowPatcher --main|--firstpass <in.dll> <out.dll>");
            return 2;
        }
        if (args[0] == "--main") PatchAssemblyCSharp(args[1], args[2]);
        else PatchFirstpass(args[1], args[2]);
        return 0;
    }
}
