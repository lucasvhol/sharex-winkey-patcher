// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ShareX.WinKeyPatcher
{
    internal enum PatchStatus
    {
        NotFound,
        Original,
        PartiallyPatched,
        Patched
    }

    internal sealed class ShareXInstallInfo
    {
        public string DirectoryPath;
        public string Version;
        public PatchStatus Status;
        public bool IsRunning;
        public bool HasBackups;
    }

    internal static class PatcherCore
    {
        public const string HelperTypeFullName = "ShareX.HelpersLib.WinKeyHookHelper";

        public static string DetectShareXDirectory()
        {
            // 1. Running ShareX process
            foreach (var p in Process.GetProcessesByName("ShareX"))
            {
                try
                {
                    string dir = Path.GetDirectoryName(p.MainModule.FileName);
                    if (IsValidShareXDir(dir)) return dir;
                }
                catch { }
            }

            // 2. Common install locations
            string[] candidates = new[]
            {
                @"C:\Program Files\ShareX",
                @"C:\Program Files (x86)\ShareX",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\ShareX"),
                @"C:\Program Files (x86)\Steam\steamapps\common\ShareX"
            };
            foreach (string c in candidates)
            {
                if (IsValidShareXDir(c)) return c;
            }

            // 3. Uninstall registry keys (HKLM & HKCU)
            RegistryKey[] roots = new[] { Registry.LocalMachine, Registry.CurrentUser };
            string[] regPaths = new[]
            {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
            };
            foreach (var root in roots)
            {
                foreach (string regPath in regPaths)
                {
                    try
                    {
                        using (var key = root.OpenSubKey(regPath))
                        {
                            if (key == null) continue;
                            foreach (string subName in key.GetSubKeyNames())
                            {
                                using (var sub = key.OpenSubKey(subName))
                                {
                                    if (sub == null) continue;
                                    string name = sub.GetValue("DisplayName") as string;
                                    if (name != null && name.IndexOf("ShareX", StringComparison.OrdinalIgnoreCase) >= 0)
                                    {
                                        string loc = sub.GetValue("InstallLocation") as string;
                                        if (IsValidShareXDir(loc)) return loc.TrimEnd('\\');
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                }
            }

            return @"C:\Program Files\ShareX";
        }

        public static bool IsValidShareXDir(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            return File.Exists(Path.Combine(dir, "ShareX.HelpersLib.dll"))
                && File.Exists(Path.Combine(dir, "ShareX.dll"));
        }

        public static ShareXInstallInfo Inspect(string targetDir)
        {
            var info = new ShareXInstallInfo
            {
                DirectoryPath = targetDir ?? string.Empty,
                Version = "Unknown",
                Status = PatchStatus.NotFound
            };

            if (!IsValidShareXDir(targetDir)) return info;

            string helpersPath = Path.Combine(targetDir, "ShareX.HelpersLib.dll");
            string shareXPath = Path.Combine(targetDir, "ShareX.dll");

            try
            {
                var fvi = FileVersionInfo.GetVersionInfo(shareXPath);
                if (!string.IsNullOrEmpty(fvi.ProductVersion)) info.Version = fvi.ProductVersion;
                else if (!string.IsNullOrEmpty(fvi.FileVersion)) info.Version = fvi.FileVersion;
            }
            catch { }

            info.IsRunning = IsShareXRunningInDir(targetDir);
            info.HasBackups = File.Exists(helpersPath + ".bak") || File.Exists(shareXPath + ".bak");

            try
            {
                using (var helpers = AssemblyDefinition.ReadAssembly(helpersPath, new ReaderParameters { InMemory = true }))
                using (var sharex = AssemblyDefinition.ReadAssembly(shareXPath, new ReaderParameters { InMemory = true }))
                {
                    bool hp = IsHelpersLibPatched(helpers);
                    bool sp = IsShareXDllPatched(sharex);
                    if (hp && sp) info.Status = PatchStatus.Patched;
                    else if (hp || sp) info.Status = PatchStatus.PartiallyPatched;
                    else info.Status = PatchStatus.Original;
                }
            }
            catch
            {
                info.Status = PatchStatus.NotFound;
            }

            return info;
        }

        public static bool CloseShareXInDir(string targetDir, Action<string> log)
        {
            string fullTarget = Path.GetFullPath(targetDir).TrimEnd('\\');
            bool closedAny = false;
            foreach (var p in Process.GetProcessesByName("ShareX"))
            {
                try
                {
                    string fn = p.MainModule.FileName;
                    string procDir = fn != null ? Path.GetDirectoryName(fn).TrimEnd('\\') : null;
                    if (!string.Equals(procDir, fullTarget, StringComparison.OrdinalIgnoreCase)) continue;

                    closedAny = true;
                    log("Closing running ShareX (PID " + p.Id + ")...");
                    if (!p.CloseMainWindow() || !p.WaitForExit(3000))
                    {
                        p.Kill();
                        p.WaitForExit(3000);
                    }
                }
                catch (Exception ex)
                {
                    log("Warning: could not stop ShareX process: " + ex.Message);
                }
            }
            if (closedAny) System.Threading.Thread.Sleep(400);
            return !IsShareXRunningInDir(targetDir);
        }

        public static void LaunchShareX(string targetDir, Action<string> log)
        {
            string exe = Path.Combine(targetDir, "ShareX.exe");
            if (!File.Exists(exe))
            {
                log("ShareX.exe not found at: " + exe);
                return;
            }
            Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = targetDir, UseShellExecute = true });
            log("Launched ShareX.");
        }

        public static void ApplyPatch(string targetDir, Action<string> log)
        {
            if (!IsValidShareXDir(targetDir))
                throw new DirectoryNotFoundException("ShareX.HelpersLib.dll or ShareX.dll not found in: " + targetDir);

            if (IsShareXRunningInDir(targetDir))
                throw new InvalidOperationException("ShareX is currently running. Close ShareX before patching.");

            string helpersPath = Path.Combine(targetDir, "ShareX.HelpersLib.dll");
            string shareXPath = Path.Combine(targetDir, "ShareX.dll");
            byte[] originalHelpers = File.ReadAllBytes(helpersPath);
            byte[] originalShareX = File.ReadAllBytes(shareXPath);
            byte[] patchedHelpers = null;
            byte[] patchedShareX = null;

            using (var resolver = new DefaultAssemblyResolver())
            {
                resolver.AddSearchDirectory(targetDir);
                var readerParams = new ReaderParameters { AssemblyResolver = resolver, InMemory = true };
                using (var helpers = AssemblyDefinition.ReadAssembly(new MemoryStream(originalHelpers), readerParams))
                {
                    if (!IsHelpersLibPatched(helpers))
                    {
                        if (helpers.MainModule.GetType(HelperTypeFullName) != null)
                        {
                            byte[] backup = ReadMatchingBackup(helpersPath, originalHelpers, true);
                            using (var clean = AssemblyDefinition.ReadAssembly(new MemoryStream(backup), readerParams))
                            {
                                PatchHelpersLib(clean);
                                patchedHelpers = SerializeAssembly(clean);
                            }
                        }
                        else
                        {
                            PatchHelpersLib(helpers);
                            patchedHelpers = SerializeAssembly(helpers);
                        }
                    }
                }

                using (var sharex = AssemblyDefinition.ReadAssembly(new MemoryStream(originalShareX), readerParams))
                {
                    if (!IsShareXDllPatched(sharex))
                    {
                        PatchShareXDll(sharex, patchedHelpers ?? originalHelpers);
                        patchedShareX = SerializeAssembly(sharex);
                    }
                }
            }

            // Do not change either DLL until both generated assemblies have been verified.
            using (var h = AssemblyDefinition.ReadAssembly(new MemoryStream(patchedHelpers ?? originalHelpers)))
            using (var s = AssemblyDefinition.ReadAssembly(new MemoryStream(patchedShareX ?? originalShareX)))
            {
                if (!IsHelpersLibPatched(h) || !IsShareXDllPatched(s))
                    throw new InvalidOperationException("Generated patch did not pass marker verification.");
            }

            if (patchedHelpers == null && patchedShareX == null)
            {
                log("ShareX is already patched.");
                return;
            }

            EnsureCurrentBackup(helpersPath, originalHelpers, true, log);
            EnsureCurrentBackup(shareXPath, originalShareX, false, log);
            var changes = new Dictionary<string, byte[]>();
            if (patchedHelpers != null) changes.Add(helpersPath, patchedHelpers);
            if (patchedShareX != null) changes.Add(shareXPath, patchedShareX);
            ReplaceAssemblies(targetDir, changes, new Dictionary<string, byte[]> {
                { helpersPath, originalHelpers }, { shareXPath, originalShareX }
            }, log);
        }

        public static bool RestoreBackups(string targetDir, Action<string> log)
        {
            if (!IsValidShareXDir(targetDir))
                throw new DirectoryNotFoundException("ShareX assemblies not found in: " + targetDir);
            if (IsShareXRunningInDir(targetDir))
                throw new InvalidOperationException("ShareX is currently running. Close ShareX before restoring.");

            var changes = new Dictionary<string, byte[]>();
            var originals = new Dictionary<string, byte[]>();
            foreach (string name in new[] { "ShareX.HelpersLib.dll", "ShareX.dll" })
            {
                string path = Path.Combine(targetDir, name);
                byte[] current = File.ReadAllBytes(path);
                originals.Add(path, current);
                bool helpers = name == "ShareX.HelpersLib.dll";
                if (IsModifiedAssembly(current, helpers))
                    changes.Add(path, ReadMatchingBackup(path, current, helpers));
            }
            if (changes.Count == 0)
            {
                log("ShareX is already original.");
                return true;
            }
            ReplaceAssemblies(targetDir, changes, originals, log);
            return true;
        }

        private static byte[] SerializeAssembly(AssemblyDefinition assembly)
        {
            using (var stream = new MemoryStream())
            {
                assembly.Write(stream);
                return stream.ToArray();
            }
        }

        private static bool IsModifiedAssembly(byte[] bytes, bool helpers)
        {
            using (var assembly = AssemblyDefinition.ReadAssembly(new MemoryStream(bytes)))
                return helpers ? assembly.MainModule.GetType(HelperTypeFullName) != null : IsShareXDllPatched(assembly);
        }

        private static byte[] ReadMatchingBackup(string path, byte[] current, bool helpers)
        {
            string backupPath = path + ".bak";
            if (!File.Exists(backupPath))
                throw new InvalidOperationException("Matching original backup missing for " + path + ". Reinstall ShareX before proceeding.");

            byte[] backup = File.ReadAllBytes(backupPath);
            using (var original = AssemblyDefinition.ReadAssembly(new MemoryStream(backup)))
            using (var installed = AssemblyDefinition.ReadAssembly(new MemoryStream(current)))
            {
                if (original.Name.FullName != installed.Name.FullName ||
                    original.MainModule.Mvid != installed.MainModule.Mvid ||
                    IsModifiedAssembly(backup, helpers))
                    throw new InvalidOperationException("Backup does not match the installed assembly or is already patched: " + backupPath);
            }
            return backup;
        }

        private static void EnsureCurrentBackup(string path, byte[] current, bool helpers, Action<string> log)
        {
            if (IsModifiedAssembly(current, helpers))
            {
                ReadMatchingBackup(path, current, helpers);
                return;
            }
            string backup = path + ".bak";
            if (File.Exists(backup) && File.ReadAllBytes(backup).SequenceEqual(current)) return;
            string stage = backup + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(stage, current);
                if (File.Exists(backup)) File.Replace(stage, backup, null);
                else File.Move(stage, backup);
                log("Saved current original backup: " + Path.GetFileName(backup));
            }
            finally
            {
                if (File.Exists(stage)) File.Delete(stage);
            }
        }

        // Each replacement is atomic on a supported filesystem. Roll back completed
        // replacements on a caught failure; retain recovery files if rollback fails.
        private static void ReplaceAssemblies(string targetDir, Dictionary<string, byte[]> changes,
            Dictionary<string, byte[]> originals, Action<string> log)
        {
            var stages = new Dictionary<string, string>();
            var recovery = new Dictionary<string, string>();
            var completed = new List<string>();
            bool preserveRecovery = false;
            try
            {
                foreach (var entry in changes)
                {
                    string stage = entry.Key + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    stages.Add(entry.Key, stage);
                    File.WriteAllBytes(stage, entry.Value);
                    recovery.Add(entry.Key, stage + ".rollback");
                }
                if (IsShareXRunningInDir(targetDir))
                    throw new InvalidOperationException("ShareX restarted before the patch could be committed.");
                foreach (var entry in originals)
                    if (!File.ReadAllBytes(entry.Key).SequenceEqual(entry.Value))
                        throw new IOException("Assembly changed during patch preparation: " + entry.Key);

                foreach (var entry in changes)
                {
                    File.Replace(stages[entry.Key], entry.Key, recovery[entry.Key]);
                    completed.Add(entry.Key);
                    if (!File.ReadAllBytes(entry.Key).SequenceEqual(entry.Value))
                        throw new IOException("Replacement verification failed: " + entry.Key);
                    log("Updated " + Path.GetFileName(entry.Key));
                }
            }
            catch (Exception failure)
            {
                var errors = new List<string>();
                foreach (string path in completed.AsEnumerable().Reverse())
                {
                    try
                    {
                        File.Replace(recovery[path], path, null);
                        log("Rolled back " + Path.GetFileName(path));
                    }
                    catch (Exception rollbackFailure)
                    {
                        preserveRecovery = true;
                        errors.Add(recovery[path] + ": " + rollbackFailure.Message);
                    }
                }
                if (errors.Count > 0)
                    throw new IOException("Rollback incomplete. Recovery files retained: " + string.Join("; ", errors), failure);
                throw;
            }
            finally
            {
                foreach (string path in stages.Values.Concat(preserveRecovery ? Enumerable.Empty<string>() : recovery.Values.AsEnumerable()))
                {
                    try { if (File.Exists(path)) File.Delete(path); }
                    catch (Exception ex) { log("Could not remove temporary file " + path + ": " + ex.Message); }
                }
            }
        }

        public static bool IsShareXRunningInDir(string targetDir)
        {
            if (string.IsNullOrEmpty(targetDir)) return false;
            string fullTarget = Path.GetFullPath(targetDir).TrimEnd('\\');
            foreach (var p in Process.GetProcessesByName("ShareX"))
            {
                try
                {
                    string fn = p.MainModule.FileName;
                    string procDir = fn != null ? Path.GetDirectoryName(fn).TrimEnd('\\') : null;
                    if (string.Equals(procDir, fullTarget, StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch { }
            }
            return false;
        }

        private static bool IsHelpersLibPatched(AssemblyDefinition helpers)
        {
            var t = helpers.MainModule.GetType(HelperTypeFullName);
            return t != null && t.Fields.Any(f => f.Name == "PatchV3");
        }

        private static bool IsShareXDllPatched(AssemblyDefinition sharex)
        {
            var svc = sharex.MainModule.GetType("ShareX.HotkeySettingsAvaloniaService");
            if (svc == null) return false;

            var allMethods = new List<MethodDefinition>(svc.Methods);
            foreach (var nested in svc.NestedTypes) allMethods.AddRange(nested.Methods);

            foreach (var m in allMethods)
            {
                if (!m.HasBody) continue;
                foreach (var ins in m.Body.Instructions)
                {
                    MethodReference mr = ins.Operand as MethodReference;
                    if (mr != null && mr.DeclaringType.FullName == HelperTypeFullName && mr.Name == "SetCaptureMode")
                        return true;
                }
            }
            return false;
        }

        private static void PatchHelpersLib(AssemblyDefinition helpers)
        {
            var mod = helpers.MainModule;
            mod.Attributes |= ModuleAttributes.ILOnly;
            var ts = mod.TypeSystem;

            var hostType = mod.GetType("ShareX.HelpersLib.WindowsHotkeyHost");
            if (hostType == null) throw new InvalidOperationException("WindowsHotkeyHost not found. Is this ShareX v19+ (Avalonia)?");
            var hotkeyInfoType = mod.GetType("ShareX.HelpersLib.HotkeyInfo");
            if (hotkeyInfoType == null) throw new InvalidOperationException("HotkeyInfo not found.");
            var inputKeyType = mod.GetType("ShareX.HelpersLib.InputKey");
            if (inputKeyType == null) throw new InvalidOperationException("InputKey not found.");
            var modifiersType = mod.GetType("ShareX.HelpersLib.Modifiers");
            if (modifiersType == null) throw new InvalidOperationException("Modifiers not found.");
            var hotkeyEventHandlerType = mod.GetType("ShareX.HelpersLib.HotkeyEventHandler");
            if (hotkeyEventHandlerType == null) throw new InvalidOperationException("HotkeyEventHandler not found.");
            var nativeMethodsType = mod.GetType("ShareX.HelpersLib.NativeMethods");
            if (nativeMethodsType == null) throw new InvalidOperationException("NativeMethods not found.");
            var hookProcType = mod.GetType("ShareX.HelpersLib.HookProc") ?? mod.GetType("ShareX.HelpersLib.NativeMethods/HookProc");
            if (hookProcType == null) throw new InvalidOperationException("HookProc not found.");

            var sysRuntime = mod.AssemblyReferences.First(a => a.Name == "System.Runtime");
            var sysCollections = mod.AssemblyReferences.First(a => a.Name == "System.Collections");
            var sysInterop = mod.AssemblyReferences.First(a => a.Name == "System.Runtime.InteropServices");
            var avaloniaBase = mod.AssemblyReferences.First(a => a.Name == "Avalonia.Base");

            var envTypeRef = new TypeReference("System", "Environment", mod, sysRuntime);
            var actionTypeRef = new TypeReference("System", "Action", mod, sysRuntime);
            var marshalTypeRef = new TypeReference("System.Runtime.InteropServices", "Marshal", mod, sysInterop);
            var dispatcherTypeRef = new TypeReference("Avalonia.Threading", "Dispatcher", mod, avaloniaBase);
            var dispatcherPriorityRef = new TypeReference("Avalonia.Threading", "DispatcherPriority", mod, avaloniaBase) { IsValueType = true };
            var listGenericRef = new TypeReference("System.Collections.Generic", "List`1", mod, sysCollections);
            listGenericRef.GenericParameters.Add(new GenericParameter(listGenericRef));

            var getProcessIdRef = new MethodReference("get_ProcessId", ts.Int32, envTypeRef);
            var marshalReadInt32Ref = new MethodReference("ReadInt32", ts.Int32, marshalTypeRef);
            marshalReadInt32Ref.Parameters.Add(new ParameterDefinition(ts.IntPtr));
            marshalReadInt32Ref.Parameters.Add(new ParameterDefinition(ts.Int32));

            var actionCtorRef = new MethodReference(".ctor", ts.Void, actionTypeRef) { HasThis = true };
            actionCtorRef.Parameters.Add(new ParameterDefinition(ts.Object));
            actionCtorRef.Parameters.Add(new ParameterDefinition(ts.IntPtr));

            var getUiThreadRef = new MethodReference("get_UIThread", dispatcherTypeRef, dispatcherTypeRef);
            var dispatcherPostRef = new MethodReference("Post", ts.Void, dispatcherTypeRef) { HasThis = true };
            dispatcherPostRef.Parameters.Add(new ParameterDefinition(actionTypeRef));
            dispatcherPostRef.Parameters.Add(new ParameterDefinition(dispatcherPriorityRef));

            var hookProcCtor = hookProcType.Methods.First(m => m.IsConstructor);
            var hotkeyPressField = hostType.Fields.First(f => f.Name == "HotkeyPress");
            var hotkeyEventInvoke = hotkeyEventHandlerType.Methods.First(m => m.Name == "Invoke");
            var checkRepeatMethod = hostType.Methods.First(m => m.Name == "CheckRepeatLimitTime");

            var canFireMethod = new MethodDefinition("CanFireHookHotkey", MethodAttributes.Assembly | MethodAttributes.HideBySig, ts.Boolean);
            {
                var il = canFireMethod.Body.GetILProcessor();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Call, checkRepeatMethod);
                il.Emit(OpCodes.Ret);
            }
            hostType.Methods.Add(canFireMethod);

            var raisePressMethod = new MethodDefinition("RaiseHookHotkeyPress", MethodAttributes.Assembly | MethodAttributes.HideBySig, ts.Void);
            raisePressMethod.Parameters.Add(new ParameterDefinition("id", ParameterAttributes.None, ts.UInt16));
            raisePressMethod.Parameters.Add(new ParameterDefinition("key", ParameterAttributes.None, inputKeyType));
            raisePressMethod.Parameters.Add(new ParameterDefinition("mods", ParameterAttributes.None, modifiersType));
            {
                var il = raisePressMethod.Body.GetILProcessor();
                var lblInvoke = il.Create(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, hotkeyPressField);
                il.Emit(OpCodes.Dup);
                il.Emit(OpCodes.Brtrue_S, lblInvoke);
                il.Emit(OpCodes.Pop);
                il.Emit(OpCodes.Ret);
                il.Append(lblInvoke);
                il.Emit(OpCodes.Ldarg_2);
                il.Emit(OpCodes.Ldarg_3);
                il.Emit(OpCodes.Callvirt, hotkeyEventInvoke);
                il.Emit(OpCodes.Ret);
            }
            hostType.Methods.Add(raisePressMethod);

            var helperType = new TypeDefinition(
                "ShareX.HelpersLib",
                "WinKeyHookHelper",
                TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit,
                ts.Object);
            mod.Types.Add(helperType);

            var objCtor = new MethodReference(".ctor", ts.Void, ts.Object) { HasThis = true };

            var entryType = new TypeDefinition("", "HookEntry", TypeAttributes.NestedPrivate | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit, ts.Object);
            helperType.NestedTypes.Add(entryType);
            var entryHostField = new FieldDefinition("Host", FieldAttributes.Public, hostType);
            var entryHotkeyField = new FieldDefinition("Hotkey", FieldAttributes.Public, hotkeyInfoType);
            entryType.Fields.Add(entryHostField);
            entryType.Fields.Add(entryHotkeyField);

            var entryCtor = new MethodDefinition(".ctor", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, ts.Void);
            entryCtor.Parameters.Add(new ParameterDefinition("host", ParameterAttributes.None, hostType));
            entryCtor.Parameters.Add(new ParameterDefinition("hotkey", ParameterAttributes.None, hotkeyInfoType));
            {
                var il = entryCtor.Body.GetILProcessor();
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Call, objCtor);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Stfld, entryHostField);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_2); il.Emit(OpCodes.Stfld, entryHotkeyField);
                il.Emit(OpCodes.Ret);
            }
            entryType.Methods.Add(entryCtor);

            var payloadType = new TypeDefinition("", "DispatchPayload", TypeAttributes.NestedPrivate | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit, ts.Object);
            helperType.NestedTypes.Add(payloadType);
            var pHostField = new FieldDefinition("Host", FieldAttributes.Public, hostType);
            var pIdField = new FieldDefinition("Id", FieldAttributes.Public, ts.UInt16);
            var pKeyField = new FieldDefinition("Key", FieldAttributes.Public, inputKeyType);
            var pModsField = new FieldDefinition("Mods", FieldAttributes.Public, modifiersType);
            payloadType.Fields.Add(pHostField);
            payloadType.Fields.Add(pIdField);
            payloadType.Fields.Add(pKeyField);
            payloadType.Fields.Add(pModsField);

            var payloadCtor = new MethodDefinition(".ctor", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, ts.Void);
            payloadCtor.Parameters.Add(new ParameterDefinition("host", ParameterAttributes.None, hostType));
            payloadCtor.Parameters.Add(new ParameterDefinition("id", ParameterAttributes.None, ts.UInt16));
            payloadCtor.Parameters.Add(new ParameterDefinition("key", ParameterAttributes.None, inputKeyType));
            payloadCtor.Parameters.Add(new ParameterDefinition("mods", ParameterAttributes.None, modifiersType));
            {
                var il = payloadCtor.Body.GetILProcessor();
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Call, objCtor);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Stfld, pHostField);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_2); il.Emit(OpCodes.Stfld, pIdField);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_3); il.Emit(OpCodes.Stfld, pKeyField);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_S, payloadCtor.Parameters[3]); il.Emit(OpCodes.Stfld, pModsField);
                il.Emit(OpCodes.Ret);
            }
            payloadType.Methods.Add(payloadCtor);

            var payloadRun = new MethodDefinition("Run", MethodAttributes.Public, ts.Void);
            {
                var il = payloadRun.Body.GetILProcessor();
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, pHostField);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, pIdField);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, pKeyField);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, pModsField);
                il.Emit(OpCodes.Callvirt, raisePressMethod);
                il.Emit(OpCodes.Ret);
            }
            payloadType.Methods.Add(payloadRun);

            var listEntryType = new GenericInstanceType(listGenericRef);
            listEntryType.GenericArguments.Add(entryType);
            var listCtor = new MethodReference(".ctor", ts.Void, listEntryType) { HasThis = true };
            var listGetCount = new MethodReference("get_Count", ts.Int32, listEntryType) { HasThis = true };
            var listGetItem = new MethodReference("get_Item", listGenericRef.GenericParameters[0], listEntryType) { HasThis = true };
            listGetItem.Parameters.Add(new ParameterDefinition(ts.Int32));
            var listAdd = new MethodReference("Add", ts.Void, listEntryType) { HasThis = true };
            listAdd.Parameters.Add(new ParameterDefinition(listGenericRef.GenericParameters[0]));
            var listRemoveAt = new MethodReference("RemoveAt", ts.Void, listEntryType) { HasThis = true };
            listRemoveAt.Parameters.Add(new ParameterDefinition(ts.Int32));

            var hookHandleField = new FieldDefinition("_hookHandle", FieldAttributes.Private | FieldAttributes.Static, ts.IntPtr);
            var hookProcField = new FieldDefinition("_hookProc", FieldAttributes.Private | FieldAttributes.Static, hookProcType);
            var entriesField = new FieldDefinition("_entries", FieldAttributes.Private | FieldAttributes.Static | FieldAttributes.InitOnly, listEntryType);
            var isCapturingField = new FieldDefinition("_isCapturing", FieldAttributes.Private | FieldAttributes.Static, ts.Boolean);
            var processIdField = new FieldDefinition("_processId", FieldAttributes.Private | FieldAttributes.Static, ts.Int32);
            var patchV3Field = new FieldDefinition("PatchV3", FieldAttributes.Private | FieldAttributes.Static | FieldAttributes.InitOnly, ts.Int32);
            helperType.Fields.Add(hookHandleField);
            helperType.Fields.Add(hookProcField);
            helperType.Fields.Add(entriesField);
            helperType.Fields.Add(isCapturingField);
            helperType.Fields.Add(processIdField);
            helperType.Fields.Add(patchV3Field);

            var cctor = new MethodDefinition(".cctor", MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, ts.Void);
            {
                var il = cctor.Body.GetILProcessor();
                il.Emit(OpCodes.Newobj, listCtor);
                il.Emit(OpCodes.Stsfld, entriesField);
                il.Emit(OpCodes.Ret);
            }
            helperType.Methods.Add(cctor);

            var user32 = new ModuleReference("user32.dll");
            mod.ModuleReferences.Add(user32);

            var getAsyncKeyStateMethod = new MethodDefinition("GetAsyncKeyState", MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.PInvokeImpl | MethodAttributes.HideBySig, ts.Int16);
            getAsyncKeyStateMethod.IsPreserveSig = true;
            getAsyncKeyStateMethod.Parameters.Add(new ParameterDefinition("vKey", ParameterAttributes.None, ts.Int32));
            getAsyncKeyStateMethod.PInvokeInfo = new PInvokeInfo(PInvokeAttributes.CallConvWinapi | PInvokeAttributes.SupportsLastError, "GetAsyncKeyState", user32);
            helperType.Methods.Add(getAsyncKeyStateMethod);

            var postMessageMethod = new MethodDefinition("PostMessage", MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.PInvokeImpl | MethodAttributes.HideBySig, ts.Boolean);
            postMessageMethod.IsPreserveSig = true;
            postMessageMethod.Parameters.Add(new ParameterDefinition("hWnd", ParameterAttributes.None, ts.IntPtr));
            postMessageMethod.Parameters.Add(new ParameterDefinition("msg", ParameterAttributes.None, ts.UInt32));
            postMessageMethod.Parameters.Add(new ParameterDefinition("wParam", ParameterAttributes.None, ts.IntPtr));
            postMessageMethod.Parameters.Add(new ParameterDefinition("lParam", ParameterAttributes.None, ts.IntPtr));
            postMessageMethod.PInvokeInfo = new PInvokeInfo(PInvokeAttributes.CallConvWinapi | PInvokeAttributes.SupportsLastError, "PostMessageW", user32);
            helperType.Methods.Add(postMessageMethod);

            var keybdEventMethod = new MethodDefinition("keybd_event", MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.PInvokeImpl | MethodAttributes.HideBySig, ts.Void);
            keybdEventMethod.IsPreserveSig = true;
            keybdEventMethod.Parameters.Add(new ParameterDefinition("bVk", ParameterAttributes.None, ts.Byte));
            keybdEventMethod.Parameters.Add(new ParameterDefinition("bScan", ParameterAttributes.None, ts.Byte));
            keybdEventMethod.Parameters.Add(new ParameterDefinition("dwFlags", ParameterAttributes.None, ts.UInt32));
            keybdEventMethod.Parameters.Add(new ParameterDefinition("dwExtraInfo", ParameterAttributes.None, ts.UIntPtr));
            keybdEventMethod.PInvokeInfo = new PInvokeInfo(PInvokeAttributes.CallConvWinapi, "keybd_event", user32);
            helperType.Methods.Add(keybdEventMethod);

            var setHookEx = nativeMethodsType.Methods.First(m => m.Name == "SetWindowsHookEx");
            var unhookEx = nativeMethodsType.Methods.First(m => m.Name == "UnhookWindowsHookEx");
            var callNextHook = nativeMethodsType.Methods.First(m => m.Name == "CallNextHookEx");
            var getModuleHandle = nativeMethodsType.Methods.First(m => m.Name == "GetModuleHandle");
            var getForegroundWindow = nativeMethodsType.Methods.First(m => m.Name == "GetForegroundWindow");
            var getWindowThreadPid = nativeMethodsType.Methods.First(m => m.Name == "GetWindowThreadProcessId");

            var hiGetWin = hotkeyInfoType.Methods.First(m => m.Name == "get_Win");
            var hiGetKeyCode = hotkeyInfoType.Methods.First(m => m.Name == "get_KeyCode");
            var hiGetModifiers = hotkeyInfoType.Methods.First(m => m.Name == "get_ModifiersEnum");
            var hiGetId = hotkeyInfoType.Methods.First(m => m.Name == "get_ID");

            var isModifierVk = new MethodDefinition("IsModifierVk", MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig, ts.Boolean);
            isModifierVk.Parameters.Add(new ParameterDefinition("vk", ParameterAttributes.None, ts.Int32));
            {
                var il = isModifierVk.Body.GetILProcessor();
                var retTrue = il.Create(OpCodes.Ldc_I4_1);
                var retFalse = il.Create(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldc_I4_S, (sbyte)0x10); il.Emit(OpCodes.Beq_S, retTrue);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldc_I4_S, (sbyte)0x11); il.Emit(OpCodes.Beq_S, retTrue);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldc_I4_S, (sbyte)0x12); il.Emit(OpCodes.Beq_S, retTrue);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldc_I4_S, (sbyte)0x5B); il.Emit(OpCodes.Beq_S, retTrue);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldc_I4_S, (sbyte)0x5C); il.Emit(OpCodes.Beq_S, retTrue);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldc_I4, 0xA0); il.Emit(OpCodes.Blt_S, retFalse);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldc_I4, 0xA5); il.Emit(OpCodes.Bgt_S, retFalse);
                il.Append(retTrue); il.Emit(OpCodes.Ret);
                il.Append(retFalse); il.Emit(OpCodes.Ret);
            }
            helperType.Methods.Add(isModifierVk);

            var suppressStartMenu = new MethodDefinition("SuppressStartMenu", MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig, ts.Void);
            {
                var il = suppressStartMenu.Body.GetILProcessor();
                il.Emit(OpCodes.Ldc_I4, 0xFF);
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Ldc_I4_2);
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Conv_U);
                il.Emit(OpCodes.Call, keybdEventMethod);
                il.Emit(OpCodes.Ret);
            }
            helperType.Methods.Add(suppressStartMenu);

            var hookCallback = new MethodDefinition("HookCallback", MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig, ts.IntPtr);
            hookCallback.Parameters.Add(new ParameterDefinition("nCode", ParameterAttributes.None, ts.Int32));
            hookCallback.Parameters.Add(new ParameterDefinition("wParam", ParameterAttributes.None, ts.IntPtr));
            hookCallback.Parameters.Add(new ParameterDefinition("lParam", ParameterAttributes.None, ts.IntPtr));
            hookCallback.Body.InitLocals = true;
            var vVk = new VariableDefinition(ts.Int32);
            var vMods = new VariableDefinition(ts.Int32);
            var vFg = new VariableDefinition(ts.IntPtr);
            var vPid = new VariableDefinition(ts.UInt32);
            var vScan = new VariableDefinition(ts.Int32);
            var vIdx = new VariableDefinition(ts.Int32);
            var vEntry = new VariableDefinition(entryType);
            var vPrio = new VariableDefinition(dispatcherPriorityRef);
            hookCallback.Body.Variables.Add(vVk);
            hookCallback.Body.Variables.Add(vMods);
            hookCallback.Body.Variables.Add(vFg);
            hookCallback.Body.Variables.Add(vPid);
            hookCallback.Body.Variables.Add(vScan);
            hookCallback.Body.Variables.Add(vIdx);
            hookCallback.Body.Variables.Add(vEntry);
            hookCallback.Body.Variables.Add(vPrio);
            {
                var il = hookCallback.Body.GetILProcessor();
                var lblCallNext = il.Create(OpCodes.Ldsfld, hookHandleField);
                var lblKeyOk = il.Create(OpCodes.Ldarg_2);
                var lblCheckCtrl = il.Create(OpCodes.Ldc_I4_S, (sbyte)0x11);
                var lblCheckShift = il.Create(OpCodes.Ldc_I4_S, (sbyte)0x10);
                var lblCheckAlt = il.Create(OpCodes.Ldc_I4_S, (sbyte)0x12);
                var lblNotCapturing = il.Create(OpCodes.Ldc_I4_8);
                var lblLoopInit = il.Create(OpCodes.Ldc_I4_0);
                var lblLoopCheck = il.Create(OpCodes.Ldloc, vIdx);
                var lblLoopBody = il.Create(OpCodes.Ldsfld, entriesField);
                var lblLoopNext = il.Create(OpCodes.Ldloc, vIdx);
                var lblSwallow = il.Create(OpCodes.Call, suppressStartMenu);
                var lblWinDown = il.Create(OpCodes.Ldsfld, isCapturingField);

                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Blt, lblCallNext);

                il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldc_I4, 0x0100); il.Emit(OpCodes.Conv_I); il.Emit(OpCodes.Beq_S, lblKeyOk);
                il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldc_I4, 0x0104); il.Emit(OpCodes.Conv_I); il.Emit(OpCodes.Bne_Un, lblCallNext);

                il.Append(lblKeyOk);
                il.Emit(OpCodes.Ldc_I4_8); il.Emit(OpCodes.Call, marshalReadInt32Ref);
                il.Emit(OpCodes.Ldc_I4_S, (sbyte)0x10); il.Emit(OpCodes.And); il.Emit(OpCodes.Brtrue, lblCallNext);

                il.Emit(OpCodes.Ldarg_2); il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Call, marshalReadInt32Ref);
                il.Emit(OpCodes.Stloc, vVk);
                il.Emit(OpCodes.Ldloc, vVk); il.Emit(OpCodes.Call, isModifierVk); il.Emit(OpCodes.Brtrue, lblCallNext);

                il.Emit(OpCodes.Ldc_I4_S, (sbyte)0x5B); il.Emit(OpCodes.Call, getAsyncKeyStateMethod);
                il.Emit(OpCodes.Ldc_I4, 0x8000); il.Emit(OpCodes.And); il.Emit(OpCodes.Brtrue_S, lblWinDown);
                il.Emit(OpCodes.Ldc_I4_S, (sbyte)0x5C); il.Emit(OpCodes.Call, getAsyncKeyStateMethod);
                il.Emit(OpCodes.Ldc_I4, 0x8000); il.Emit(OpCodes.And); il.Emit(OpCodes.Brfalse, lblCallNext);

                il.Append(lblWinDown);
                il.Emit(OpCodes.Brfalse, lblNotCapturing);
                il.Emit(OpCodes.Call, getForegroundWindow); il.Emit(OpCodes.Stloc, vFg);
                il.Emit(OpCodes.Ldloc, vFg); il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Conv_I); il.Emit(OpCodes.Beq, lblCallNext);
                il.Emit(OpCodes.Ldloc, vFg); il.Emit(OpCodes.Ldloca, vPid); il.Emit(OpCodes.Call, getWindowThreadPid); il.Emit(OpCodes.Pop);
                il.Emit(OpCodes.Ldloc, vPid); il.Emit(OpCodes.Ldsfld, processIdField); il.Emit(OpCodes.Bne_Un, lblCallNext);

                il.Emit(OpCodes.Ldarg_2); il.Emit(OpCodes.Ldc_I4_4); il.Emit(OpCodes.Call, marshalReadInt32Ref); il.Emit(OpCodes.Stloc, vScan);
                il.Emit(OpCodes.Call, suppressStartMenu);
                il.Emit(OpCodes.Ldloc, vFg);
                il.Emit(OpCodes.Ldc_I4, 0x0100);
                il.Emit(OpCodes.Ldloc, vVk); il.Emit(OpCodes.Conv_I);
                il.Emit(OpCodes.Ldc_I4_1);
                il.Emit(OpCodes.Ldloc, vScan); il.Emit(OpCodes.Ldc_I4, 0xFF); il.Emit(OpCodes.And);
                il.Emit(OpCodes.Ldc_I4_S, (sbyte)16); il.Emit(OpCodes.Shl); il.Emit(OpCodes.Or); il.Emit(OpCodes.Conv_I);
                il.Emit(OpCodes.Call, postMessageMethod); il.Emit(OpCodes.Pop);
                il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Conv_I); il.Emit(OpCodes.Ret);

                il.Append(lblNotCapturing);
                il.Emit(OpCodes.Stloc, vMods);

                il.Append(lblCheckCtrl);
                il.Emit(OpCodes.Call, getAsyncKeyStateMethod); il.Emit(OpCodes.Ldc_I4, 0x8000); il.Emit(OpCodes.And); il.Emit(OpCodes.Brfalse_S, lblCheckShift);
                il.Emit(OpCodes.Ldloc, vMods); il.Emit(OpCodes.Ldc_I4_2); il.Emit(OpCodes.Or); il.Emit(OpCodes.Stloc, vMods);

                il.Append(lblCheckShift);
                il.Emit(OpCodes.Call, getAsyncKeyStateMethod); il.Emit(OpCodes.Ldc_I4, 0x8000); il.Emit(OpCodes.And); il.Emit(OpCodes.Brfalse_S, lblCheckAlt);
                il.Emit(OpCodes.Ldloc, vMods); il.Emit(OpCodes.Ldc_I4_4); il.Emit(OpCodes.Or); il.Emit(OpCodes.Stloc, vMods);

                il.Append(lblCheckAlt);
                il.Emit(OpCodes.Call, getAsyncKeyStateMethod); il.Emit(OpCodes.Ldc_I4, 0x8000); il.Emit(OpCodes.And); il.Emit(OpCodes.Brfalse_S, lblLoopInit);
                il.Emit(OpCodes.Ldloc, vMods); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Or); il.Emit(OpCodes.Stloc, vMods);

                il.Append(lblLoopInit);
                il.Emit(OpCodes.Stloc, vIdx);
                il.Emit(OpCodes.Br, lblLoopCheck);

                il.Append(lblLoopBody);
                il.Emit(OpCodes.Ldloc, vIdx); il.Emit(OpCodes.Callvirt, listGetItem); il.Emit(OpCodes.Stloc, vEntry);
                il.Emit(OpCodes.Ldloc, vEntry); il.Emit(OpCodes.Ldfld, entryHotkeyField); il.Emit(OpCodes.Callvirt, hiGetKeyCode);
                il.Emit(OpCodes.Ldloc, vVk); il.Emit(OpCodes.Bne_Un, lblLoopNext);

                il.Emit(OpCodes.Ldloc, vEntry); il.Emit(OpCodes.Ldfld, entryHotkeyField); il.Emit(OpCodes.Callvirt, hiGetModifiers);
                il.Emit(OpCodes.Ldloc, vMods); il.Emit(OpCodes.Bne_Un, lblLoopNext);

                il.Emit(OpCodes.Ldloc, vEntry); il.Emit(OpCodes.Ldfld, entryHostField); il.Emit(OpCodes.Callvirt, canFireMethod);
                il.Emit(OpCodes.Brfalse_S, lblSwallow);

                il.Emit(OpCodes.Call, getUiThreadRef);
                il.Emit(OpCodes.Ldloc, vEntry); il.Emit(OpCodes.Ldfld, entryHostField);
                il.Emit(OpCodes.Ldloc, vEntry); il.Emit(OpCodes.Ldfld, entryHotkeyField); il.Emit(OpCodes.Callvirt, hiGetId);
                il.Emit(OpCodes.Ldloc, vEntry); il.Emit(OpCodes.Ldfld, entryHotkeyField); il.Emit(OpCodes.Callvirt, hiGetKeyCode);
                il.Emit(OpCodes.Ldloc, vMods);
                il.Emit(OpCodes.Newobj, payloadCtor);
                il.Emit(OpCodes.Ldftn, payloadRun);
                il.Emit(OpCodes.Newobj, actionCtorRef);
                il.Emit(OpCodes.Ldloca, vPrio);
                il.Emit(OpCodes.Initobj, dispatcherPriorityRef);
                il.Emit(OpCodes.Ldloc, vPrio);
                il.Emit(OpCodes.Callvirt, dispatcherPostRef);

                il.Append(lblSwallow);
                il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Conv_I); il.Emit(OpCodes.Ret);

                il.Append(lblLoopNext);
                il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Add); il.Emit(OpCodes.Stloc, vIdx);

                il.Append(lblLoopCheck);
                il.Emit(OpCodes.Ldsfld, entriesField); il.Emit(OpCodes.Callvirt, listGetCount);
                il.Emit(OpCodes.Blt, lblLoopBody);

                il.Append(lblCallNext);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldarg_2);
                il.Emit(OpCodes.Call, callNextHook); il.Emit(OpCodes.Ret);
            }
            helperType.Methods.Add(hookCallback);

            var ensureHook = new MethodDefinition("EnsureHook", MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig, ts.Void);
            {
                var il = ensureHook.Body.GetILProcessor();
                var lblRet = il.Create(OpCodes.Ret);
                var lblPidOk = il.Create(OpCodes.Ldnull);
                il.Emit(OpCodes.Ldsfld, hookHandleField); il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Conv_I); il.Emit(OpCodes.Bne_Un_S, lblRet);
                il.Emit(OpCodes.Ldsfld, processIdField); il.Emit(OpCodes.Brtrue_S, lblPidOk);
                il.Emit(OpCodes.Call, getProcessIdRef); il.Emit(OpCodes.Stsfld, processIdField);
                il.Append(lblPidOk);
                il.Emit(OpCodes.Ldftn, hookCallback); il.Emit(OpCodes.Newobj, hookProcCtor); il.Emit(OpCodes.Stsfld, hookProcField);
                il.Emit(OpCodes.Ldc_I4_S, (sbyte)13);
                il.Emit(OpCodes.Ldsfld, hookProcField);
                il.Emit(OpCodes.Ldnull); il.Emit(OpCodes.Call, getModuleHandle);
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Call, setHookEx);
                il.Emit(OpCodes.Stsfld, hookHandleField);
                il.Append(lblRet);
            }
            helperType.Methods.Add(ensureHook);

            var maybeRemoveHook = new MethodDefinition("MaybeRemoveHook", MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig, ts.Void);
            {
                var il = maybeRemoveHook.Body.GetILProcessor();
                var lblRet = il.Create(OpCodes.Ret);
                il.Emit(OpCodes.Ldsfld, entriesField); il.Emit(OpCodes.Callvirt, listGetCount); il.Emit(OpCodes.Brtrue_S, lblRet);
                il.Emit(OpCodes.Ldsfld, isCapturingField); il.Emit(OpCodes.Brtrue_S, lblRet);
                il.Emit(OpCodes.Ldsfld, hookHandleField); il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Conv_I); il.Emit(OpCodes.Beq_S, lblRet);
                il.Emit(OpCodes.Ldsfld, hookHandleField); il.Emit(OpCodes.Call, unhookEx); il.Emit(OpCodes.Pop);
                il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Conv_I); il.Emit(OpCodes.Stsfld, hookHandleField);
                il.Emit(OpCodes.Ldnull); il.Emit(OpCodes.Stsfld, hookProcField);
                il.Append(lblRet);
            }
            helperType.Methods.Add(maybeRemoveHook);

            var setCaptureMode = new MethodDefinition("SetCaptureMode", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, ts.Void);
            setCaptureMode.Parameters.Add(new ParameterDefinition("capturing", ParameterAttributes.None, ts.Boolean));
            {
                var il = setCaptureMode.Body.GetILProcessor();
                var lblFalse = il.Create(OpCodes.Call, maybeRemoveHook);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Stsfld, isCapturingField);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Brfalse_S, lblFalse);
                il.Emit(OpCodes.Call, ensureHook); il.Emit(OpCodes.Ret);
                il.Append(lblFalse); il.Emit(OpCodes.Ret);
            }
            helperType.Methods.Add(setCaptureMode);

            var tryRegister = new MethodDefinition("TryRegisterWinHotkey", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, ts.Boolean);
            tryRegister.Parameters.Add(new ParameterDefinition("host", ParameterAttributes.None, hostType));
            tryRegister.Parameters.Add(new ParameterDefinition("hotkey", ParameterAttributes.None, hotkeyInfoType));
            tryRegister.Body.InitLocals = true;
            var rIdx = new VariableDefinition(ts.Int32);
            tryRegister.Body.Variables.Add(rIdx);
            {
                var il = tryRegister.Body.GetILProcessor();
                var lblRetFalse = il.Create(OpCodes.Ldc_I4_0);
                var lblLoopCheck = il.Create(OpCodes.Ldloc, rIdx);
                var lblLoopBody = il.Create(OpCodes.Ldsfld, entriesField);
                var lblLoopNext = il.Create(OpCodes.Ldloc, rIdx);

                il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Callvirt, hiGetWin); il.Emit(OpCodes.Brfalse_S, lblRetFalse);
                il.Emit(OpCodes.Call, ensureHook);
                il.Emit(OpCodes.Ldsfld, hookHandleField); il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Conv_I); il.Emit(OpCodes.Beq_S, lblRetFalse);

                il.Emit(OpCodes.Ldsfld, entriesField); il.Emit(OpCodes.Callvirt, listGetCount);
                il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Sub); il.Emit(OpCodes.Stloc, rIdx);
                il.Emit(OpCodes.Br_S, lblLoopCheck);

                il.Append(lblLoopBody);
                il.Emit(OpCodes.Ldloc, rIdx); il.Emit(OpCodes.Callvirt, listGetItem);
                il.Emit(OpCodes.Ldfld, entryHotkeyField); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Bne_Un_S, lblLoopNext);
                il.Emit(OpCodes.Ldsfld, entriesField); il.Emit(OpCodes.Ldloc, rIdx); il.Emit(OpCodes.Callvirt, listRemoveAt);

                il.Append(lblLoopNext);
                il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Sub); il.Emit(OpCodes.Stloc, rIdx);
                il.Append(lblLoopCheck);
                il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Bge_S, lblLoopBody);

                il.Emit(OpCodes.Ldsfld, entriesField);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Newobj, entryCtor);
                il.Emit(OpCodes.Callvirt, listAdd);
                il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Ret);

                il.Append(lblRetFalse);
                il.Emit(OpCodes.Ret);
            }
            helperType.Methods.Add(tryRegister);

            var tryUnregister = new MethodDefinition("TryUnregisterWinHotkey", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, ts.Boolean);
            tryUnregister.Parameters.Add(new ParameterDefinition("host", ParameterAttributes.None, hostType));
            tryUnregister.Parameters.Add(new ParameterDefinition("hotkey", ParameterAttributes.None, hotkeyInfoType));
            tryUnregister.Body.InitLocals = true;
            var uIdx = new VariableDefinition(ts.Int32);
            var uRemoved = new VariableDefinition(ts.Boolean);
            tryUnregister.Body.Variables.Add(uIdx);
            tryUnregister.Body.Variables.Add(uRemoved);
            {
                var il = tryUnregister.Body.GetILProcessor();
                var lblLoopCheck = il.Create(OpCodes.Ldloc, uIdx);
                var lblLoopBody = il.Create(OpCodes.Ldsfld, entriesField);
                var lblLoopNext = il.Create(OpCodes.Ldloc, uIdx);
                var lblRetFalse = il.Create(OpCodes.Ldc_I4_0);

                il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Stloc, uRemoved);
                il.Emit(OpCodes.Ldsfld, entriesField); il.Emit(OpCodes.Callvirt, listGetCount);
                il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Sub); il.Emit(OpCodes.Stloc, uIdx);
                il.Emit(OpCodes.Br_S, lblLoopCheck);

                il.Append(lblLoopBody);
                il.Emit(OpCodes.Ldloc, uIdx); il.Emit(OpCodes.Callvirt, listGetItem);
                il.Emit(OpCodes.Ldfld, entryHotkeyField); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Bne_Un_S, lblLoopNext);
                il.Emit(OpCodes.Ldsfld, entriesField); il.Emit(OpCodes.Ldloc, uIdx); il.Emit(OpCodes.Callvirt, listRemoveAt);
                il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Stloc, uRemoved);

                il.Append(lblLoopNext);
                il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Sub); il.Emit(OpCodes.Stloc, uIdx);
                il.Append(lblLoopCheck);
                il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Bge_S, lblLoopBody);

                il.Emit(OpCodes.Ldloc, uRemoved); il.Emit(OpCodes.Brfalse_S, lblRetFalse);
                il.Emit(OpCodes.Call, maybeRemoveHook);
                il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Ret);
                il.Append(lblRetFalse); il.Emit(OpCodes.Ret);
            }
            helperType.Methods.Add(tryUnregister);

            var cleanupHost = new MethodDefinition("CleanupHost", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, ts.Void);
            cleanupHost.Parameters.Add(new ParameterDefinition("host", ParameterAttributes.None, hostType));
            cleanupHost.Body.InitLocals = true;
            var cIdx = new VariableDefinition(ts.Int32);
            cleanupHost.Body.Variables.Add(cIdx);
            {
                var il = cleanupHost.Body.GetILProcessor();
                var lblLoopCheck = il.Create(OpCodes.Ldloc, cIdx);
                var lblLoopBody = il.Create(OpCodes.Ldsfld, entriesField);
                var lblLoopNext = il.Create(OpCodes.Ldloc, cIdx);

                il.Emit(OpCodes.Ldsfld, entriesField); il.Emit(OpCodes.Callvirt, listGetCount);
                il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Sub); il.Emit(OpCodes.Stloc, cIdx);
                il.Emit(OpCodes.Br_S, lblLoopCheck);

                il.Append(lblLoopBody);
                il.Emit(OpCodes.Ldloc, cIdx); il.Emit(OpCodes.Callvirt, listGetItem);
                il.Emit(OpCodes.Ldfld, entryHostField); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Bne_Un_S, lblLoopNext);
                il.Emit(OpCodes.Ldsfld, entriesField); il.Emit(OpCodes.Ldloc, cIdx); il.Emit(OpCodes.Callvirt, listRemoveAt);

                il.Append(lblLoopNext);
                il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Sub); il.Emit(OpCodes.Stloc, cIdx);
                il.Append(lblLoopCheck);
                il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Bge_S, lblLoopBody);

                il.Emit(OpCodes.Call, maybeRemoveHook);
                il.Emit(OpCodes.Ret);
            }
            helperType.Methods.Add(cleanupHost);

            // Hook WindowsHotkeyHost.RegisterHotkey
            {
                var regMethod = hostType.Methods.First(m => m.Name == "RegisterHotkey");
                var il = regMethod.Body.GetILProcessor();
                var callReg = regMethod.Body.Instructions.First(i =>
                    i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "RegisterHotKey");
                var brTrue = callReg.Next;
                var registeredTarget = (Instruction)brTrue.Operand;
                var afterBrTrue = brTrue.Next;

                il.InsertBefore(afterBrTrue, il.Create(OpCodes.Ldarg_0));
                il.InsertBefore(afterBrTrue, il.Create(OpCodes.Ldarg_1));
                il.InsertBefore(afterBrTrue, il.Create(OpCodes.Call, tryRegister));
                il.InsertBefore(afterBrTrue, il.Create(OpCodes.Brtrue, registeredTarget));
            }

            // Hook WindowsHotkeyHost.UnregisterHotkey
            {
                var unregMethod = hostType.Methods.First(m => m.Name == "UnregisterHotkey");
                var il = unregMethod.Body.GetILProcessor();
                var callUnreg = unregMethod.Body.Instructions.First(i =>
                    i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "UnregisterHotKey");
                var globalDel = unregMethod.Body.Instructions.First(i =>
                    i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "GlobalDeleteAtom");
                var cleanupTarget = globalDel.Previous.Previous;

                var branchBeforeUnreg = callUnreg.Previous;
                while (branchBeforeUnreg != null && branchBeforeUnreg.OpCode.FlowControl != FlowControl.Cond_Branch)
                    branchBeforeUnreg = branchBeforeUnreg.Previous;
                if (branchBeforeUnreg == null) throw new InvalidOperationException("Unexpected IL in UnregisterHotkey.");
                var afterCond = branchBeforeUnreg.Next;

                il.InsertBefore(afterCond, il.Create(OpCodes.Ldarg_0));
                il.InsertBefore(afterCond, il.Create(OpCodes.Ldarg_1));
                il.InsertBefore(afterCond, il.Create(OpCodes.Call, tryUnregister));
                il.InsertBefore(afterCond, il.Create(OpCodes.Brtrue, cleanupTarget));
            }

            // Hook WindowsHotkeyHost.Close
            {
                var closeMethod = hostType.Methods.First(m => m.Name == "Close");
                var il = closeMethod.Body.GetILProcessor();
                var clearCall = closeMethod.Body.Instructions.First(i =>
                    i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "Clear");
                il.InsertAfter(clearCall, il.Create(OpCodes.Call, cleanupHost));
                il.InsertAfter(clearCall, il.Create(OpCodes.Ldarg_0));
            }
        }

        private static void PatchShareXDll(AssemblyDefinition sharex, byte[] patchedHelpers)
        {
            var mod = sharex.MainModule;
            mod.Attributes |= ModuleAttributes.ILOnly;
            var svc = mod.GetType("ShareX.HotkeySettingsAvaloniaService");
            if (svc == null) throw new InvalidOperationException("ShareX.HotkeySettingsAvaloniaService not found.");

            var setCaptureMethod = svc.Methods.FirstOrDefault(m => m.Name == "SetCaptureMode");
            if (setCaptureMethod == null || !setCaptureMethod.HasBody)
                throw new InvalidOperationException("SetCaptureMode not found.");

            MethodDefinition targetMethod = null;
            FieldDefinition captureField = null;

            // Version-resilient lookup: follow ldftn delegate target if SetCaptureMode dispatches to a lambda
            var ldftn = setCaptureMethod.Body.Instructions.FirstOrDefault(i => i.OpCode == OpCodes.Ldftn);
            if (ldftn != null && ldftn.Operand is MethodReference)
            {
                targetMethod = ((MethodReference)ldftn.Operand).Resolve();
                if (targetMethod != null && targetMethod.DeclaringType != null)
                {
                    captureField = targetMethod.DeclaringType.Fields.FirstOrDefault(f => f.FieldType.FullName == "System.Boolean");
                }
            }

            using (var helpers = AssemblyDefinition.ReadAssembly(new MemoryStream(patchedHelpers), new ReaderParameters { InMemory = true }))
            {
                var helperType = helpers.MainModule.GetType(HelperTypeFullName);
                if (helperType == null) throw new InvalidOperationException("WinKeyHookHelper missing from ShareX.HelpersLib.dll.");
                var setCaptureRef = mod.ImportReference(helperType.Methods.First(m => m.Name == "SetCaptureMode"));

                if (targetMethod != null && captureField != null)
                {
                    var il = targetMethod.Body.GetILProcessor();
                    var first = targetMethod.Body.Instructions[0];
                    il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
                    il.InsertBefore(first, il.Create(OpCodes.Ldfld, captureField));
                    il.InsertBefore(first, il.Create(OpCodes.Call, setCaptureRef));
                }
                else
                {
                    // Fallback: patch SetCaptureMode(bool isCapturing) directly
                    var il = setCaptureMethod.Body.GetILProcessor();
                    var first = setCaptureMethod.Body.Instructions[0];
                    il.InsertBefore(first, il.Create(OpCodes.Ldarg_1));
                    il.InsertBefore(first, il.Create(OpCodes.Call, setCaptureRef));
                }
            }
        }
    }
}
