using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace GodotPlugins.Game
{
    internal static unsafe class Main
    {
        private static MethodInfo? FindGameEntry(Type type)
        {
            var method = type.GetMethod("InitializeFromGameProject",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public,
                new[] { typeof(nint), typeof(nint), typeof(nint), typeof(int) });
            return method != null && !method.ContainsGenericParameters &&
                method.ReturnType == typeof(Godot.NativeInterop.godot_bool) &&
                method.IsDefined(typeof(UnmanagedCallersOnlyAttribute), false) ? method : null;
        }

        [UnmanagedCallersOnly(EntryPoint = "godotsharp_game_main_init")]
        private static byte InitializeFromGameProject(
            nint godotDllHandle,
            nint outManagedCallbacks,
            nint unmanagedCallbacks,
            int unmanagedCallbacksSize)
        {
            try
            {
                Aurora.Bootstrapper.BootLog.Write("godotsharp_game_main_init entered.");

                string baseDir = AppContext.BaseDirectory;
                string melvorDllPath = Path.Combine(baseDir, "GamesByMalcs.Melvor2.dll");
                var context = AssemblyLoadContext.GetLoadContext(typeof(Main).Assembly)!;
                Assembly melvorAsm = File.Exists(melvorDllPath)
                    ? context.LoadFromAssemblyPath(melvorDllPath)
                    : context.LoadFromAssemblyName(new AssemblyName("GamesByMalcs.Melvor2"));

                var vanillaInit = FindGameEntry(melvorAsm.GetType("GodotPlugins.Game.Main", throwOnError: true)!);
                if (vanillaInit == null)
                {
                    Aurora.Bootstrapper.BootLog.Write("ERROR: Could not locate vanilla InitializeFromGameProject.");
                    return 0;
                }

                RuntimeHelpers.PrepareMethod(vanillaInit.MethodHandle);
                nint fnPtr = vanillaInit.MethodHandle.GetFunctionPointer();
                var initDelegate = (delegate* unmanaged<nint, nint, nint, int, Godot.NativeInterop.godot_bool>)fnPtr;
                byte result = (byte)initDelegate(godotDllHandle, outManagedCallbacks, unmanagedCallbacks, unmanagedCallbacksSize);

                Aurora.Bootstrapper.BootLog.Write($"Vanilla InitializeFromGameProject returned {result}.");

                if (result != 0)
                {
                    _ = Aurora.Bootstrapper.Startup.ScheduleAsync(baseDir);
                }

                return result;
            }
            catch (Exception ex)
            {
                Aurora.Bootstrapper.BootLog.Write($"FATAL bootstrap exception: {ex}");
                Console.Error.WriteLine($"[AuroraBootstrapper] Fatal bootstrap exception: {ex}");
                return 0;
            }
        }
    }
}

namespace Aurora.Bootstrapper
{
    internal static class Startup
    {
        public static async System.Threading.Tasks.Task ScheduleAsync(string directory)
        {
            // Godot 4.8 creates its dispatcher after InitializeFromGameProject returns.
            // Read only managed state until it can queue work for the engine thread.
            try
            {
                for (int attempt = 0; attempt < 600; attempt++)
                {
                    await System.Threading.Tasks.Task.Delay(10).ConfigureAwait(false);
                    Godot.GodotSynchronizationContext dispatcher;
                    try { dispatcher = Godot.Dispatcher.SynchronizationContext; }
                    catch (NullReferenceException) { continue; } // Scheduler not initialized yet.
                    if (dispatcher == null) continue;
                    dispatcher.Post(_ => ModDirectoryLoader.LoadAllMods(directory), null);
                    return;
                }
                BootLog.Write("Godot dispatcher did not start.");
            }
            catch (Exception error)
            {
                BootLog.Write($"Cannot schedule Aurora modules: {error}");
            }
        }
    }

    internal static class BootLog
    {
        public static void Write(string message) => Console.WriteLine($"[Aurora] {message}");
    }

    internal static class ModDirectoryLoader
    {
        private static readonly AssemblyLoadContext Context =
            AssemblyLoadContext.GetLoadContext(typeof(ModDirectoryLoader).Assembly)!;
        private static int started;

        public static void LoadAllMods(string managedDir)
        {
            if (System.Threading.Interlocked.Exchange(ref started, 1) != 0) return;
            try
            {
                string mods = ModulesPath(managedDir);
                string registry = Path.Combine(mods, "aurora-v1.txt");
                if (!File.Exists(registry) || Linked(mods) || Linked(registry)) return;
                var records = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in File.ReadLines(registry, new System.Text.UTF8Encoding(false, true)))
                {
                    var row = line.Split('=');
                    if (row.Length != 2 || !System.Text.RegularExpressions.Regex.IsMatch(
                            row[0], @"\AAurora(?:\.Bootstrapper|[A-Za-z0-9]{1,48})\z") ||
                        !System.Text.RegularExpressions.Regex.IsMatch(row[1], @"\A[A-F0-9]{64}\z") ||
                        !records.TryAdd(row[0], row[1]))
                        throw new InvalidDataException("Invalid or duplicate Aurora record");
                }
                if (!records.Remove("Aurora.Bootstrapper", out string? self) || records.Count == 0)
                    throw new InvalidDataException("Incomplete Aurora registry");
                string runtime = typeof(ModDirectoryLoader).Assembly.Location;
                if (Linked(runtime) || Hash(File.ReadAllBytes(runtime)) != self)
                    throw new InvalidDataException("Runtime differs from installed copy");

                // Resolve all identities before the first entry observes the set of loaded modules.
                var pending = new List<(string Id, MethodInfo Method)>();
                foreach (var (id, digest) in records)
                {
                    try { pending.Add((id, Resolve(mods, id, digest))); }
                    catch (Exception error) { BootLog.Write($"Skipping module {id}: {error.Message}"); }
                }
                foreach (var (id, method) in pending)
                {
                    try
                    {
                        method.Invoke(null, null);
                        BootLog.Write($"Started {id}");
                    }
                    catch (Exception error) { BootLog.Write($"Cannot start {id}: {error.GetBaseException().Message}"); }
                }
            }
            catch (Exception error)
            {
                BootLog.Write($"Cannot read Aurora registry: {error.Message}");
            }
        }

        private static string ModulesPath(string managedDir)
        {
            var root = Directory.GetParent(Path.TrimEndingDirectorySeparator(managedDir));
            if (root?.Name == "Resources" && root.Parent?.Name == "Contents" &&
                root.Parent.Parent is { Extension: ".app" } app)
                root = app.Parent;
            return Path.Combine(root?.FullName ?? throw new DirectoryNotFoundException(), "mods");
        }

        private static bool Linked(string path) =>
            (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

        private static string Hash(byte[] data) =>
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data));

        private static MethodInfo Resolve(string mods, string id, string expected)
        {
            string folder = Path.Combine(mods, id);
            string name = id + ".Core";
            string file = Path.Combine(folder, name + ".dll");
            if (Linked(folder) || Linked(file)) throw new IOException("Linked path");
            byte[] bytes = File.ReadAllBytes(file);
            if (Hash(bytes) != expected)
                throw new InvalidDataException("Module differs from installed copy");
            using var input = new MemoryStream(bytes, writable: false);
            using (var pe = new PEReader(input, PEStreamOptions.LeaveOpen))
            {
                MetadataReader metadata = pe.GetMetadataReader();
                if (metadata.GetString(metadata.GetAssemblyDefinition().Name) != name)
                    throw new InvalidDataException("Assembly identity mismatch");
            }
            foreach (var loaded in Context.Assemblies)
                if (string.Equals(loaded.GetName().Name, name, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Module identity already loaded");
            input.Position = 0;
            var assembly = Context.LoadFromStream(input);
            var entry = assembly.GetType(name + ".Entry", throwOnError: true)!;
            var method = entry.GetMethod("OnStandaloneLoad", BindingFlags.Public | BindingFlags.Static |
                BindingFlags.DeclaredOnly, Type.EmptyTypes);
            if (method == null || method.ReturnType != typeof(void) || method.ContainsGenericParameters)
                throw new MissingMethodException(entry.FullName, "OnStandaloneLoad");
            return method;
        }
    }
}
