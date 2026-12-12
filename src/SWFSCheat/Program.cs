using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class SWFSCheat
{
    const string CheatFieldName = "CheatReveal";
    const string CheatAntidoteFieldName = "CheatAntidote";
    const string ApplyMethodName = "CheatRevealApply";
    const string ClearMethodName = "CheatRevealClear";

    static void Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine("usage: patcher <inputAssembly> <outputAssembly> [managedDir]");
            return;
        }

        string input = Path.GetFullPath(args[0]);
        string output = Path.GetFullPath(args[1]);
        string managedDir = args.Length >= 3 ? Path.GetFullPath(args[2]) : Path.GetDirectoryName(input) ?? Directory.GetCurrentDirectory();

        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(managedDir);
        resolver.AddSearchDirectory(Path.GetDirectoryName(input) ?? Directory.GetCurrentDirectory());

        var readerParams = new ReaderParameters { AssemblyResolver = resolver, ReadWrite = false };
        using var asm = AssemblyDefinition.ReadAssembly(input, readerParams);
        var module = asm.MainModule;

        var dgm = module.Types.FirstOrDefault(t => t.Name == "DrinkingGameManager")
                  ?? throw new Exception("DrinkingGameManager not found");
        var cup = module.Types.FirstOrDefault(t => t.Name == "CupButton")
                  ?? throw new Exception("CupButton not found");

        // Avoid double patching
        if (dgm.Fields.Any(f => f.Name == CheatFieldName))
            throw new Exception("Already patched: " + CheatFieldName);

        var cupsField = dgm.Fields.FirstOrDefault(f => f.Name == "cups")
                        ?? throw new Exception("DrinkingGameManager.cups not found");
        var cupIndexField = cup.Fields.FirstOrDefault(f => f.Name == "cupIndex")
                            ?? throw new Exception("CupButton.cupIndex not found");
        var revealHighlightColorField = dgm.Fields.FirstOrDefault(f => f.Name == "revealHighlightColor")
                            ?? throw new Exception("revealHighlightColor not found");
        var sweetHighlightColorField = dgm.Fields.FirstOrDefault(f => f.Name == "sweetHighlightColor")
                            ?? throw new Exception("sweetHighlightColor not found");
        var sweetCupIndexField = dgm.Fields.FirstOrDefault(f => f.Name == "sweetCupIndex")
                            ?? throw new Exception("sweetCupIndex not found");

        var isDrunkGetter = cup.Methods.FirstOrDefault(m => m.Name == "get_IsDrunk" && m.Parameters.Count == 0)
                            ?? throw new Exception("CupButton.get_IsDrunk not found");
        var showPoisonHint = cup.Methods.FirstOrDefault(m => m.Name == "ShowPoisonHint" && m.Parameters.Count == 1)
                            ?? throw new Exception("CupButton.ShowPoisonHint not found");
        var showSweetHint = cup.Methods.FirstOrDefault(m => m.Name == "ShowSweetHint" && m.Parameters.Count == 1)
                            ?? throw new Exception("CupButton.ShowSweetHint not found");
        var clearHint = cup.Methods.FirstOrDefault(m => m.Name == "ClearHint" && m.Parameters.Count == 0)
                            ?? throw new Exception("CupButton.ClearHint not found");
        var isPoison = dgm.Methods.FirstOrDefault(m => m.Name == "IsPoison" && m.Parameters.Count == 1)
                            ?? throw new Exception("DrinkingGameManager.IsPoison not found");
        var canUseAntidote = dgm.Methods.FirstOrDefault(m => m.Name == "get_CanUseAntidote" && m.Parameters.Count == 0)
                            ?? throw new Exception("get_CanUseAntidote not found");
        var useAntidote = dgm.Methods.FirstOrDefault(m => m.Name == "UseAntidote" && m.Parameters.Count == 0)
                            ?? throw new Exception("UseAntidote not found");
        var antidoteArmedField = dgm.Fields.FirstOrDefault(f => f.Name == "antidoteArmed")
                            ?? throw new Exception("antidoteArmed not found");
        var canClickReveal = dgm.Methods.FirstOrDefault(m => m.Name == "get_CanClickReveal" && m.Parameters.Count == 0)
                            ?? throw new Exception("get_CanClickReveal not found");
        var useReveal = dgm.Methods.FirstOrDefault(m => m.Name == "UseReveal" && m.Parameters.Count == 0)
                            ?? throw new Exception("UseReveal not found");
        var refreshPowerUpUI = dgm.Methods.FirstOrDefault(m => m.Name == "RefreshPowerUpUI" && m.Parameters.Count == 0)
                            ?? throw new Exception("RefreshPowerUpUI not found");
        // Add static bool DrinkingGameManager.CheatReveal
        var cheatField = new FieldDefinition(CheatFieldName, FieldAttributes.Public | FieldAttributes.Static, module.TypeSystem.Boolean);
        dgm.Fields.Add(cheatField);

        // Add static bool DrinkingGameManager.CheatAntidote
        var cheatAntidoteField = new FieldDefinition(CheatAntidoteFieldName, FieldAttributes.Public | FieldAttributes.Static, module.TypeSystem.Boolean);
        dgm.Fields.Add(cheatAntidoteField);

        // Create instance void CheatRevealApply()
        var applyMethod = new MethodDefinition(ApplyMethodName, MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Void);
        dgm.Methods.Add(applyMethod);
        EmitCheatRevealApply(applyMethod, module, dgm, cup, cupsField, cupIndexField,
            revealHighlightColorField, sweetHighlightColorField, sweetCupIndexField,
            isDrunkGetter, showPoisonHint, showSweetHint, clearHint, isPoison);

        // Create instance void CheatRevealClear()
        var clearMethod = new MethodDefinition(ClearMethodName, MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Void);
        dgm.Methods.Add(clearMethod);
        EmitCheatRevealClear(clearMethod, module, dgm, cup, cupsField, clearHint);

        // Patch get_CanClickReveal: if (CheatReveal) return true; ...
        PrependCheatCheckToReturnTrue(canClickReveal, cheatField);

        // Patch UseReveal: if (CheatReveal) { CheatRevealApply(); return; } ...
        PrependCheatRevealShortcut(useReveal, cheatField, applyMethod);

        // Patch RefreshPowerUpUI revealButton shown expression: CheatReveal || (revealUnlocked && HasGained("reveal"))
        PatchPowerUpButtonShown(refreshPowerUpUI, "revealButton", cheatField);

        // Patch antidote availability, use, and button display.
        PrependCheatCheckToReturnTrue(canUseAntidote, cheatAntidoteField);
        PrependCheatAntidoteShortcut(useAntidote, cheatAntidoteField, antidoteArmedField, refreshPowerUpUI);
        PatchPowerUpButtonShown(refreshPowerUpUI, "antidoteButton", cheatAntidoteField);

        // Add void Update() toggles: F7 antidote, F8 reveal; F9 unlock-all is in BackgroundMusic.
        if (dgm.Methods.Any(m => m.Name == "Update" && m.Parameters.Count == 0))
            throw new Exception("DrinkingGameManager.Update already exists; manual merge required");
        var update = new MethodDefinition("Update", MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Void);
        dgm.Methods.Add(update);
        EmitUpdate(update, module, cheatField, cheatAntidoteField, antidoteArmedField, applyMethod, clearMethod, refreshPowerUpUI);

        // F9: unlock every shipped scene immediately, from any scene.
        var gameProgress = module.Types.FirstOrDefault(t => t.Name == "GameProgress")
                           ?? throw new Exception("GameProgress not found");
        var gameCatalog = module.Types.FirstOrDefault(t => t.Name == "GameCatalog")
                           ?? throw new Exception("GameCatalog not found");
        var galleryWindow = module.Types.FirstOrDefault(t => t.Name == "GalleryWindow")
                           ?? throw new Exception("GalleryWindow not found");
        var unlockAllScenes = new MethodDefinition("CheatUnlockAllScenes", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, module.TypeSystem.Void);
        gameProgress.Methods.Add(unlockAllScenes);
        EmitCheatUnlockAllScenes(unlockAllScenes, module, gameProgress, gameCatalog);

        var backgroundMusic = module.Types.FirstOrDefault(t => t.Name == "BackgroundMusic")
                           ?? throw new Exception("BackgroundMusic not found");
        var backgroundMusicUpdate = backgroundMusic.Methods.FirstOrDefault(m => m.Name == "Update" && m.Parameters.Count == 0 && !m.IsStatic)
                           ?? throw new Exception("BackgroundMusic.Update not found");
        PrependF9UnlockAllScenes(backgroundMusicUpdate, module, unlockAllScenes, galleryWindow);

        // Write output
        var dir = Path.GetDirectoryName(output);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        asm.Write(output);
        Console.WriteLine("Patched OK -> " + output);
        Console.WriteLine("Cheat field: DrinkingGameManager." + CheatFieldName);
        Console.WriteLine("Cheat keys: F7 antidote, F8 reveal, F9 unlock all scenes");
    }

    static void PrependCheatCheckToReturnTrue(MethodDefinition method, FieldDefinition cheatField)
    {
        var body = method.Body;
        body.InitLocals = true;
        var origFirst = body.Instructions.First();
        var il = body.GetILProcessor();

        var ldCheat = il.Create(OpCodes.Ldsfld, cheatField);
        var brFalse = il.Create(OpCodes.Brfalse, origFirst);
        var ldTrue = il.Create(OpCodes.Ldc_I4_1);
        var ret = il.Create(OpCodes.Ret);

        il.InsertBefore(origFirst, ldCheat);
        il.InsertAfter(ldCheat, brFalse);
        il.InsertAfter(brFalse, ldTrue);
        il.InsertAfter(ldTrue, ret);
    }

    static void PrependF9UnlockAllScenes(MethodDefinition method, ModuleDefinition module, MethodDefinition unlockAllScenes, TypeDefinition galleryWindowTypeDef)
    {
        var body = method.Body;
        body.InitLocals = true;
        var origFirst = body.Instructions.First();
        var il = body.GetILProcessor();

        var inputSystemAsm = module.AssemblyResolver.Resolve(new AssemblyNameReference("Unity.InputSystem", new Version(0, 0, 0, 0)));
        var keyboardType = module.ImportReference(inputSystemAsm.MainModule.Types.First(t => t.FullName == "UnityEngine.InputSystem.Keyboard"));
        var keyControlType = module.ImportReference(inputSystemAsm.MainModule.Types.First(t => t.FullName == "UnityEngine.InputSystem.Controls.KeyControl"));

        var getCurrent = new MethodReference("get_current", keyboardType, keyboardType) { HasThis = false };
        var getF9Key = new MethodReference("get_f9Key", keyControlType, keyboardType) { HasThis = true };
        var getWasPressedThisFrame = new MethodReference("get_wasPressedThisFrame", module.TypeSystem.Boolean, keyControlType) { HasThis = true };

        var coreAsm = module.AssemblyResolver.Resolve(new AssemblyNameReference("UnityEngine.CoreModule", new Version(0, 0, 0, 0)));
        var objectTypeDef = coreAsm.MainModule.Types.First(t => t.FullName == "UnityEngine.Object");
        var objectTypeRef = module.ImportReference(objectTypeDef);
        var findObjectOfTypeDef = objectTypeDef.Methods.First(m => m.Name == "FindObjectOfType" && !m.HasGenericParameters && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "System.Type");
        var findObjectOfType = module.ImportReference(findObjectOfTypeDef);
        var systemTypeRef = new TypeReference("System", "Type", module, module.TypeSystem.CoreLibrary);
        var typeGetType = new MethodReference("GetType", systemTypeRef, systemTypeRef) { HasThis = false };
        typeGetType.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
        var galleryWindowType = module.ImportReference(galleryWindowTypeDef);

        var refresh = galleryWindowTypeDef.Methods.FirstOrDefault(m => m.Name == "Refresh" && m.Parameters.Count == 0)
                      ?? throw new Exception("GalleryWindow.Refresh not found");

        var skipRefresh = il.Create(OpCodes.Nop);
        var galleryWindowVar = new VariableDefinition(galleryWindowType);
        body.Variables.Add(galleryWindowVar);
        var injected = new List<Instruction>
        {
            il.Create(OpCodes.Call, getCurrent),
            il.Create(OpCodes.Brfalse, origFirst),
            il.Create(OpCodes.Call, getCurrent),
            il.Create(OpCodes.Callvirt, getF9Key),
            il.Create(OpCodes.Callvirt, getWasPressedThisFrame),
            il.Create(OpCodes.Brfalse, origFirst),
            il.Create(OpCodes.Call, unlockAllScenes),
            il.Create(OpCodes.Ldstr, galleryWindowTypeDef.FullName),
            il.Create(OpCodes.Call, typeGetType),
            il.Create(OpCodes.Call, findObjectOfType),
            il.Create(OpCodes.Castclass, galleryWindowType),
            il.Create(OpCodes.Stloc, galleryWindowVar),
            il.Create(OpCodes.Ldloc, galleryWindowVar),
            il.Create(OpCodes.Brfalse, skipRefresh),
            il.Create(OpCodes.Ldloc, galleryWindowVar),
            il.Create(OpCodes.Callvirt, refresh),
            skipRefresh,
        };

        foreach (var ins in injected)
            il.InsertBefore(origFirst, ins);
    }

    static void PrependCheatAntidoteShortcut(MethodDefinition method, FieldDefinition cheatField,
        FieldDefinition antidoteArmedField, MethodDefinition refreshPowerUpUI)
    {
        var body = method.Body;
        body.InitLocals = true;
        var origFirst = body.Instructions.First();
        var il = body.GetILProcessor();

        var ldCheat = il.Create(OpCodes.Ldsfld, cheatField);
        var brFalse = il.Create(OpCodes.Brfalse, origFirst);
        var armThis = il.Create(OpCodes.Ldarg_0);
        var armTrue = il.Create(OpCodes.Ldc_I4_1);
        var armStore = il.Create(OpCodes.Stfld, antidoteArmedField);
        var refreshThis = il.Create(OpCodes.Ldarg_0);
        var callRefresh = il.Create(OpCodes.Call, refreshPowerUpUI);
        var ret = il.Create(OpCodes.Ret);

        il.InsertBefore(origFirst, ldCheat);
        il.InsertAfter(ldCheat, brFalse);
        il.InsertAfter(brFalse, armThis);
        il.InsertAfter(armThis, armTrue);
        il.InsertAfter(armTrue, armStore);
        il.InsertAfter(armStore, refreshThis);
        il.InsertAfter(refreshThis, callRefresh);
        il.InsertAfter(callRefresh, ret);
    }

    static void PrependCheatRevealShortcut(MethodDefinition method, FieldDefinition cheatField, MethodDefinition applyMethod)
    {
        var body = method.Body;
        body.InitLocals = true;
        var origFirst = body.Instructions.First();
        var il = body.GetILProcessor();

        var ldCheat = il.Create(OpCodes.Ldsfld, cheatField);
        var brFalse = il.Create(OpCodes.Brfalse, origFirst);
        var ldThis = il.Create(OpCodes.Ldarg_0);
        var callApply = il.Create(OpCodes.Call, applyMethod);
        var ret = il.Create(OpCodes.Ret);

        il.InsertBefore(origFirst, ldCheat);
        il.InsertAfter(ldCheat, brFalse);
        il.InsertAfter(brFalse, ldThis);
        il.InsertAfter(ldThis, callApply);
        il.InsertAfter(callApply, ret);
    }

    static void PatchPowerUpButtonShown(MethodDefinition method, string buttonName, FieldDefinition cheatField)
    {
        var body = method.Body;
        var instructions = body.Instructions;

        // Find 'call ShowPowerUp' whose receiver came from the requested button field.
        int callIndex = -1;
        for (int i = 0; i < instructions.Count; i++)
        {
            if (instructions[i].OpCode == OpCodes.Call && instructions[i].Operand is MethodReference mr && mr.Name == "ShowPowerUp")
            {
                bool sawButton = false;
                for (int j = i - 1; j >= Math.Max(0, i - 25); j--)
                {
                    if (instructions[j].OpCode == OpCodes.Ldfld && instructions[j].Operand is FieldReference fr && fr.Name == buttonName)
                    {
                        sawButton = true;
                        break;
                    }
                    if (instructions[j].OpCode == OpCodes.Call && instructions[j].Operand is MethodReference otherCall && otherCall.Name == "ShowPowerUp")
                        break;
                }
                if (sawButton)
                {
                    callIndex = i;
                    break;
                }
            }
        }
        if (callIndex < 0) throw new Exception(buttonName + " ShowPowerUp call not found");

        int recvIndex = -1;
        for (int j = callIndex - 1; j >= Math.Max(0, callIndex - 30); j--)
        {
            if (instructions[j].OpCode == OpCodes.Ldfld && instructions[j].Operand is FieldReference fr && fr.Name == buttonName)
            {
                recvIndex = j;
                break;
            }
        }
        if (recvIndex < 0) throw new Exception("receiver " + buttonName + " not found before ShowPowerUp");
        var origFirstShown = instructions[recvIndex + 1];
        if (origFirstShown == null) throw new Exception("shown expression empty");

        // Find original branch inside shown expression that skips the false branch.
        Instruction? shownReady = null;
        for (int j = recvIndex + 1; j < callIndex; j++)
        {
            if ((instructions[j].OpCode == OpCodes.Br || instructions[j].OpCode == OpCodes.Br_S) && instructions[j].Operand is Instruction target)
            {
                shownReady = target;
                break;
            }
        }
        if (shownReady == null)
            throw new Exception("could not locate shown-expression Br target for " + buttonName);

        var il = body.GetILProcessor();
        var ldCheat = il.Create(OpCodes.Ldsfld, cheatField);
        var brFalse = il.Create(OpCodes.Brfalse, origFirstShown);
        var ldTrue = il.Create(OpCodes.Ldc_I4_1);
        var brReady = il.Create(OpCodes.Br, shownReady);

        il.InsertBefore(origFirstShown, ldCheat);
        il.InsertAfter(ldCheat, brFalse);
        il.InsertAfter(brFalse, ldTrue);
        il.InsertAfter(ldTrue, brReady);
    }

    static void EmitUpdate(MethodDefinition method, ModuleDefinition module, FieldDefinition cheatRevealField,
        FieldDefinition cheatAntidoteField, FieldDefinition antidoteArmedField, MethodDefinition applyMethod,
        MethodDefinition clearMethod, MethodDefinition refreshPowerUpUI)
    {
        var body = method.Body;
        body.InitLocals = true;
        var il = body.GetILProcessor();

        var inputSystemAsm = module.AssemblyResolver.Resolve(new AssemblyNameReference("Unity.InputSystem", new Version(0, 0, 0, 0)));
        var keyboardType = module.ImportReference(inputSystemAsm.MainModule.Types.First(t => t.FullName == "UnityEngine.InputSystem.Keyboard"));
        var keyControlType = module.ImportReference(inputSystemAsm.MainModule.Types.First(t => t.FullName == "UnityEngine.InputSystem.Controls.KeyControl"));

        var getCurrent = new MethodReference("get_current", keyboardType, keyboardType) { HasThis = false };
        var getWasPressedThisFrame = new MethodReference("get_wasPressedThisFrame", module.TypeSystem.Boolean, keyControlType) { HasThis = true };
        var getF7Key = new MethodReference("get_f7Key", keyControlType, keyboardType) { HasThis = true };
        var getF8Key = new MethodReference("get_f8Key", keyControlType, keyboardType) { HasThis = true };

        // Labels
        var checkF8 = il.Create(OpCodes.Nop);
        var checkApply = il.Create(OpCodes.Nop);   // after reveal-toggle block
        var cleared = il.Create(OpCodes.Nop);      // reveal off branch
        var refresh = il.Create(OpCodes.Nop);      // after reveal on/off branch
        var ret = il.Create(OpCodes.Ret);

        var seq = new List<Instruction>();

        // ---- F7: toggle always-armed antidote ----
        var f7NoKeyboard = il.Create(OpCodes.Brfalse, checkF8);
        var f7NoPress = il.Create(OpCodes.Brfalse, checkF8);

        var f7Current = il.Create(OpCodes.Call, getCurrent);
        var f7CurrentAgain = il.Create(OpCodes.Call, getCurrent);
        var f7Key = il.Create(OpCodes.Callvirt, getF7Key);
        var f7WasPressed = il.Create(OpCodes.Callvirt, getWasPressedThisFrame);

        var f7ToggleLoad = il.Create(OpCodes.Ldsfld, cheatAntidoteField);
        var f7ToggleFalse = il.Create(OpCodes.Ldc_I4_0);
        var f7ToggleCeq = il.Create(OpCodes.Ceq);
        var f7ToggleStore = il.Create(OpCodes.Stsfld, cheatAntidoteField);

        var f7ArmThis = il.Create(OpCodes.Ldarg_0);
        var f7SetValue = il.Create(OpCodes.Ldsfld, cheatAntidoteField);
        var f7ArmStore = il.Create(OpCodes.Stfld, antidoteArmedField);

        var f7RefreshThis = il.Create(OpCodes.Ldarg_0);
        var f7RefreshCall = il.Create(OpCodes.Call, refreshPowerUpUI);

        seq.Add(f7Current); seq.Add(f7NoKeyboard); seq.Add(f7CurrentAgain); seq.Add(f7Key); seq.Add(f7WasPressed); seq.Add(f7NoPress);
        seq.Add(f7ToggleLoad); seq.Add(f7ToggleFalse); seq.Add(f7ToggleCeq); seq.Add(f7ToggleStore);
        seq.Add(f7ArmThis); seq.Add(f7SetValue); seq.Add(f7ArmStore);
        seq.Add(f7RefreshThis); seq.Add(f7RefreshCall);

        // ---- F8: toggle always reveal ----
        seq.Add(checkF8);
        var f8Current = il.Create(OpCodes.Call, getCurrent);
        var f8NoKeyboard = il.Create(OpCodes.Brfalse, checkApply);
        var f8CurrentAgain = il.Create(OpCodes.Call, getCurrent);
        var f8Key = il.Create(OpCodes.Callvirt, getF8Key);
        var f8WasPressed = il.Create(OpCodes.Callvirt, getWasPressedThisFrame);
        var f8NoPress = il.Create(OpCodes.Brfalse, checkApply);

        var revealToggleLoad = il.Create(OpCodes.Ldsfld, cheatRevealField);
        var revealToggleFalse = il.Create(OpCodes.Ldc_I4_0);
        var revealToggleCeq = il.Create(OpCodes.Ceq);
        var revealToggleStore = il.Create(OpCodes.Stsfld, cheatRevealField);

        var revealCheckApply = il.Create(OpCodes.Ldsfld, cheatRevealField);
        var revealBrCleared = il.Create(OpCodes.Brfalse, cleared);
        var revealApplyThis = il.Create(OpCodes.Ldarg_0);
        var revealApplyCall = il.Create(OpCodes.Call, applyMethod);
        var revealBrRefresh = il.Create(OpCodes.Br, refresh);

        var revealClearedThis = il.Create(OpCodes.Ldarg_0);
        var revealClearedCall = il.Create(OpCodes.Call, clearMethod);

        var revealRefreshThis = il.Create(OpCodes.Ldarg_0);
        var revealRefreshCall = il.Create(OpCodes.Call, refreshPowerUpUI);

        seq.Add(f8Current); seq.Add(f8NoKeyboard); seq.Add(f8CurrentAgain); seq.Add(f8Key); seq.Add(f8WasPressed); seq.Add(f8NoPress);
        seq.Add(revealToggleLoad); seq.Add(revealToggleFalse); seq.Add(revealToggleCeq); seq.Add(revealToggleStore);
        seq.Add(revealCheckApply); seq.Add(revealBrCleared); seq.Add(revealApplyThis); seq.Add(revealApplyCall); seq.Add(revealBrRefresh);
        seq.Add(cleared); seq.Add(revealClearedThis); seq.Add(revealClearedCall);
        seq.Add(refresh); seq.Add(revealRefreshThis); seq.Add(revealRefreshCall);

        // ---- Every frame while cheats are on ----
        seq.Add(checkApply);

        var antidoteCheck = il.Create(OpCodes.Ldsfld, cheatAntidoteField);
        var antidoteBrOffTarget = il.Create(OpCodes.Nop);
        var antidoteBrOff = il.Create(OpCodes.Brfalse, antidoteBrOffTarget);
        var antidoteThis = il.Create(OpCodes.Ldarg_0);
        var antidoteTrue = il.Create(OpCodes.Ldc_I4_1);
        var antidoteStore = il.Create(OpCodes.Stfld, antidoteArmedField);

        seq.Add(antidoteCheck); seq.Add(antidoteBrOff); seq.Add(antidoteThis); seq.Add(antidoteTrue); seq.Add(antidoteStore);
        seq.Add(antidoteBrOffTarget);

        var applyRevealCheck = il.Create(OpCodes.Ldsfld, cheatRevealField);
        var applyRevealBrOff = il.Create(OpCodes.Brfalse, ret);
        var applyRevealThis = il.Create(OpCodes.Ldarg_0);
        var applyRevealCall = il.Create(OpCodes.Call, applyMethod);

        seq.Add(applyRevealCheck); seq.Add(applyRevealBrOff); seq.Add(applyRevealThis); seq.Add(applyRevealCall); seq.Add(ret);

        foreach (var ins in seq) il.Append(ins);
    }

    static void EmitCheatUnlockAllScenes(MethodDefinition method, ModuleDefinition module, TypeDefinition gameProgress, TypeDefinition gameCatalog)
    {
        var body = method.Body;
        body.InitLocals = true;
        var il = body.GetILProcessor();

        var unlockMethod = gameProgress.Methods.FirstOrDefault(m => m.Name == "Unlock" && m.IsStatic && m.Parameters.Count == 1)
                           ?? throw new Exception("GameProgress.Unlock(SceneEntry) not found");
        var gameCatalogInstance = gameCatalog.Methods.FirstOrDefault(m => m.Name == "get_Instance" && m.Parameters.Count == 0)
                           ?? throw new Exception("GameCatalog.get_Instance not found");
        var scenesField = gameCatalog.Fields.FirstOrDefault(f => f.Name == "scenes")
                           ?? throw new Exception("GameCatalog.scenes not found");
        var fullVersionField = gameCatalog.Fields.FirstOrDefault(f => f.Name == "fullVersion")
                           ?? throw new Exception("GameCatalog.fullVersion not found");

        if (scenesField.FieldType is not GenericInstanceType scenesListType || scenesListType.GenericArguments.Count != 1)
            throw new Exception("GameCatalog.scenes is not a single-generic-argument list");
        var sceneType = scenesListType.GenericArguments[0];
        var listType = scenesField.FieldType;

        // Reuse Unity/Mono's own List<T> enumeration references from GameProgress.PickReward.
        var pickReward = gameProgress.Methods.FirstOrDefault(m => m.Name == "PickReward" && m.Parameters.Count == 0)
                         ?? throw new Exception("GameProgress.PickReward not found");
        var pickRewardCalls = pickReward.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>().ToList();
        var getEnumerator = pickRewardCalls.FirstOrDefault(m => m.Name == "GetEnumerator" && m.DeclaringType.FullName == listType.FullName)
                         ?? pickRewardCalls.FirstOrDefault(m => m.Name == "GetEnumerator")
                         ?? throw new Exception("List<SceneEntry>.GetEnumerator not found");
        var getCurrent = pickRewardCalls.FirstOrDefault(m => m.Name == "get_Current")
                         ?? throw new Exception("List<SceneEntry>.Enumerator.get_Current not found");
        var moveNext = pickRewardCalls.FirstOrDefault(m => m.Name == "MoveNext")
                         ?? throw new Exception("List<SceneEntry>.Enumerator.MoveNext not found");

        var playerPrefsSave = unlockMethod.Body.Instructions
            .Select(i => i.Operand)
            .OfType<MethodReference>()
            .FirstOrDefault(m => m.Name == "Save" && m.DeclaringType.Name == "PlayerPrefs");

        var catalogVar = new VariableDefinition(module.ImportReference(gameCatalog));
        var enumeratorVar = new VariableDefinition(getEnumerator.ReturnType);
        var sceneVar = new VariableDefinition(sceneType);
        body.Variables.Add(catalogVar);
        body.Variables.Add(enumeratorVar);
        body.Variables.Add(sceneVar);

        var check = il.Create(OpCodes.Nop);
        var markFullVersion = il.Create(OpCodes.Nop);
        var ret = il.Create(OpCodes.Ret);

        var seq = new List<Instruction>
        {
            il.Create(OpCodes.Call, gameCatalogInstance),
            il.Create(OpCodes.Stloc, catalogVar),
            il.Create(OpCodes.Ldloc, catalogVar),
            il.Create(OpCodes.Brfalse, ret),

            il.Create(OpCodes.Ldloc, catalogVar),
            il.Create(OpCodes.Ldfld, scenesField),
            il.Create(OpCodes.Brfalse, markFullVersion),

            il.Create(OpCodes.Ldloc, catalogVar),
            il.Create(OpCodes.Ldfld, scenesField),
            il.Create(OpCodes.Callvirt, getEnumerator),
            il.Create(OpCodes.Stloc, enumeratorVar),
            il.Create(OpCodes.Br, check),

            check,
            il.Create(OpCodes.Ldloca, enumeratorVar),
            il.Create(OpCodes.Call, moveNext),
            il.Create(OpCodes.Brfalse, markFullVersion),

            il.Create(OpCodes.Ldloca, enumeratorVar),
            il.Create(OpCodes.Call, getCurrent),
            il.Create(OpCodes.Stloc, sceneVar),
            il.Create(OpCodes.Ldloc, sceneVar),
            il.Create(OpCodes.Call, unlockMethod),
            il.Create(OpCodes.Br, check),

            markFullVersion,
            il.Create(OpCodes.Ldloc, catalogVar),
            il.Create(OpCodes.Ldc_I4_1),
            il.Create(OpCodes.Stfld, fullVersionField),
        };

        if (playerPrefsSave != null)
            seq.Add(il.Create(OpCodes.Call, playerPrefsSave));
        seq.Add(ret);

        foreach (var ins in seq) il.Append(ins);
    }

    static void EmitCheatRevealApply(MethodDefinition method, ModuleDefinition module, TypeDefinition dgm, TypeDefinition cup,
        FieldDefinition cupsField, FieldDefinition cupIndexField, FieldDefinition revealHighlightColorField,
        FieldDefinition sweetHighlightColorField, FieldDefinition sweetCupIndexField, MethodReference isDrunkGetter,
        MethodReference showPoisonHint, MethodReference showSweetHint, MethodReference clearHint, MethodReference isPoison)
    {
        var body = method.Body;
        body.InitLocals = true;
        var il = body.GetILProcessor();

        var iVar = new VariableDefinition(module.TypeSystem.Int32);   // i
        var cupVar = new VariableDefinition(module.ImportReference(cup)); // cup
        body.Variables.Add(iVar);
        body.Variables.Add(cupVar);

        var check = il.Create(OpCodes.Nop);   // loop check
        var next = il.Create(OpCodes.Nop);    // loop increment
        var end = il.Create(OpCodes.Nop);     // loop end
        var ret = il.Create(OpCodes.Ret);

        var sweetCheck = il.Create(OpCodes.Nop);
        var drunkBlock = il.Create(OpCodes.Nop);
        var drunkClearDone = il.Create(OpCodes.Nop); // not needed

        // i = 0
        var ldc0 = il.Create(OpCodes.Ldc_I4_0);
        var sti0 = il.Create(OpCodes.Stloc, iVar);
        var brCheck = il.Create(OpCodes.Br, check);

        var seq = new List<Instruction> { ldc0, sti0, brCheck };

        // check:
        seq.Add(check);
        var ldThisArr1 = il.Create(OpCodes.Ldarg_0);
        var ldCups1 = il.Create(OpCodes.Ldfld, cupsField);
        var ldLen = il.Create(OpCodes.Ldlen);
        var convI4 = il.Create(OpCodes.Conv_I4);
        var ldI1 = il.Create(OpCodes.Ldloc, iVar);
        var bleEnd = il.Create(OpCodes.Ble, end);   // len <= i => end
        seq.Add(ldThisArr1); seq.Add(ldCups1); seq.Add(ldLen); seq.Add(convI4); seq.Add(ldI1); seq.Add(bleEnd);

        // cup = cups[i]
        var ldThisArr2 = il.Create(OpCodes.Ldarg_0);
        var ldCups2 = il.Create(OpCodes.Ldfld, cupsField);
        var ldI2 = il.Create(OpCodes.Ldloc, iVar);
        var ldelem = il.Create(OpCodes.Ldelem_Ref);
        var stCup = il.Create(OpCodes.Stloc, cupVar);
        seq.Add(ldThisArr2); seq.Add(ldCups2); seq.Add(ldI2); seq.Add(ldelem); seq.Add(stCup);

        // if (cup == null) goto next;   (reference null check)
        var ldCupNullCheck = il.Create(OpCodes.Ldloc, cupVar);
        var brNull = il.Create(OpCodes.Brfalse, next);
        seq.Add(ldCupNullCheck); seq.Add(brNull);

        // if (cup.IsDrunk) { cup.ClearHint(); goto next; }
        var ldCupDrunk = il.Create(OpCodes.Ldloc, cupVar);
        var callIsDrunk = il.Create(OpCodes.Callvirt, isDrunkGetter);
        var brNotDrunk = il.Create(OpCodes.Brfalse, drunkBlock);
        // drunk path:
        var ldCupClear = il.Create(OpCodes.Ldloc, cupVar);
        var callClearDrunk = il.Create(OpCodes.Callvirt, clearHint);
        var brNextFromDrunk = il.Create(OpCodes.Br, next);
        seq.Add(ldCupDrunk); seq.Add(callIsDrunk); seq.Add(brNotDrunk); seq.Add(ldCupClear); seq.Add(callClearDrunk); seq.Add(brNextFromDrunk);

        // drunkBlock: not drunk path; check poison
        seq.Add(drunkBlock);
        var ldThisIsPoison = il.Create(OpCodes.Ldarg_0);
        var ldCupIdxPoison = il.Create(OpCodes.Ldloc, cupVar);
        var ldCupIndexPoison = il.Create(OpCodes.Ldfld, cupIndexField);
        var callIsPoison = il.Create(OpCodes.Call, isPoison);
        var brNotPoison = il.Create(OpCodes.Brfalse, sweetCheck);
        // poison:
        var ldCupPoison = il.Create(OpCodes.Ldloc, cupVar);
        var ldThisColor = il.Create(OpCodes.Ldarg_0);
        var ldRevealColor = il.Create(OpCodes.Ldfld, revealHighlightColorField);
        var callShowPoison = il.Create(OpCodes.Callvirt, showPoisonHint);
        var brNextFromPoison = il.Create(OpCodes.Br, next);
        seq.Add(ldThisIsPoison); seq.Add(ldCupIdxPoison); seq.Add(ldCupIndexPoison); seq.Add(callIsPoison); seq.Add(brNotPoison);
        seq.Add(ldCupPoison); seq.Add(ldThisColor); seq.Add(ldRevealColor); seq.Add(callShowPoison); seq.Add(brNextFromPoison);

        // sweetCheck:
        seq.Add(sweetCheck);
        var ldCupIdxSweet = il.Create(OpCodes.Ldloc, cupVar);
        var ldCupIndexSweet = il.Create(OpCodes.Ldfld, cupIndexField);
        var ldThisSweetIdx = il.Create(OpCodes.Ldarg_0);
        var ldSweetCupIndex = il.Create(OpCodes.Ldfld, sweetCupIndexField);
        var bneSweet = il.Create(OpCodes.Bne_Un, next);
        // sweet:
        var ldCupSweet = il.Create(OpCodes.Ldloc, cupVar);
        var ldThisSweetColor = il.Create(OpCodes.Ldarg_0);
        var ldSweetColor = il.Create(OpCodes.Ldfld, sweetHighlightColorField);
        var callShowSweet = il.Create(OpCodes.Callvirt, showSweetHint);
        seq.Add(ldCupIdxSweet); seq.Add(ldCupIndexSweet); seq.Add(ldThisSweetIdx); seq.Add(ldSweetCupIndex); seq.Add(bneSweet);
        seq.Add(ldCupSweet); seq.Add(ldThisSweetColor); seq.Add(ldSweetColor); seq.Add(callShowSweet);

        // next:
        seq.Add(next);
        var ldI3 = il.Create(OpCodes.Ldloc, iVar);
        var ldc1 = il.Create(OpCodes.Ldc_I4_1);
        var add = il.Create(OpCodes.Add);
        var sti1 = il.Create(OpCodes.Stloc, iVar);
        var brCheck2 = il.Create(OpCodes.Br, check);
        seq.Add(ldI3); seq.Add(ldc1); seq.Add(add); seq.Add(sti1); seq.Add(brCheck2);

        // end:
        seq.Add(end);
        seq.Add(ret);

        foreach (var ins in seq) il.Append(ins);

        // Safety: if cups array is null, return immediately.
        var firstIns = body.Instructions.First();
        var lastRet = body.Instructions.Last(i => i.OpCode == OpCodes.Ret);
        var ldThisNullCheck = il.Create(OpCodes.Ldarg_0);
        var ldCupsNullCheck = il.Create(OpCodes.Ldfld, cupsField);
        var brNoCups = il.Create(OpCodes.Brfalse, lastRet);
        il.InsertBefore(firstIns, ldThisNullCheck);
        il.InsertAfter(ldThisNullCheck, ldCupsNullCheck);
        il.InsertAfter(ldCupsNullCheck, brNoCups);
    }

    static void EmitCheatRevealClear(MethodDefinition method, ModuleDefinition module, TypeDefinition dgm, TypeDefinition cup,
        FieldDefinition cupsField, MethodReference clearHint)
    {
        var body = method.Body;
        body.InitLocals = true;
        var il = body.GetILProcessor();

        var iVar = new VariableDefinition(module.TypeSystem.Int32);
        var cupVar = new VariableDefinition(module.ImportReference(cup));
        body.Variables.Add(iVar);
        body.Variables.Add(cupVar);

        var check = il.Create(OpCodes.Nop);
        var next = il.Create(OpCodes.Nop);
        var end = il.Create(OpCodes.Nop);
        var ret = il.Create(OpCodes.Ret);

        var seq = new List<Instruction> {
            il.Create(OpCodes.Ldc_I4_0), il.Create(OpCodes.Stloc, iVar), il.Create(OpCodes.Br, check),
            check,
            il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldfld, cupsField), il.Create(OpCodes.Ldlen), il.Create(OpCodes.Conv_I4),
            il.Create(OpCodes.Ldloc, iVar), il.Create(OpCodes.Ble, end),
            il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldfld, cupsField), il.Create(OpCodes.Ldloc, iVar), il.Create(OpCodes.Ldelem_Ref), il.Create(OpCodes.Stloc, cupVar),
            il.Create(OpCodes.Ldloc, cupVar), il.Create(OpCodes.Brfalse, next),
            il.Create(OpCodes.Ldloc, cupVar), il.Create(OpCodes.Callvirt, clearHint),
            next,
            il.Create(OpCodes.Ldloc, iVar), il.Create(OpCodes.Ldc_I4_1), il.Create(OpCodes.Add), il.Create(OpCodes.Stloc, iVar), il.Create(OpCodes.Br, check),
            end,
            ret
        };
        foreach (var ins in seq) il.Append(ins);

        // Safety: if cups array is null, return immediately.
        var firstIns = body.Instructions.First();
        var lastRet = body.Instructions.Last(i => i.OpCode == OpCodes.Ret);
        var ldThisNullCheck = il.Create(OpCodes.Ldarg_0);
        var ldCupsNullCheck = il.Create(OpCodes.Ldfld, cupsField);
        var brNoCups = il.Create(OpCodes.Brfalse, lastRet);
        il.InsertBefore(firstIns, ldThisNullCheck);
        il.InsertAfter(ldThisNullCheck, ldCupsNullCheck);
        il.InsertAfter(ldCupsNullCheck, brNoCups);
    }
}
