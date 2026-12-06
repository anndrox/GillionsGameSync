using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;

namespace GillionsGameSync;

// Release B item 2(a): compile the plugin's own methods on a worker so the first framework tick does not pay for it.
// PrepareMethod compiles only; it runs no plugin code. beforefieldinit static constructors may run while compiling;
// every one in the assembly was reviewed (tests/release-b-cctor-reviewed.txt) and none reads a Dalamud service or game memory.
// No Dalamud types, so tests link it.
internal static class PreJit {
    // Types whose methods are never prepared (empty: every static constructor was reviewed, design D3).
    internal static readonly IReadOnlySet<string> ExcludedTypes = new HashSet<string>(StringComparer.Ordinal);

    internal readonly record struct Result(int Prepared, int Failed, int Total, long ElapsedMilliseconds, bool Canceled);

    internal static IEnumerable<MethodBase> Methods(Assembly assembly) {
        Type?[] types;
        try { types = assembly.GetTypes(); } catch (ReflectionTypeLoadException error) { types = error.Types; }
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (var type in types) {
            if (type is null || type.ContainsGenericParameters || ExcludedTypes.Contains(type.FullName ?? "")) continue;
            MethodBase[] members;
            try { members = [.. type.GetMethods(all), .. type.GetConstructors(all)]; } catch (Exception) { continue; }
            foreach (var method in members) if (Preparable(method)) yield return method;
        }
    }

    // Skipped (D3): generic methods, abstract methods, methods with no IL body (extern, P/Invoke, runtime-implemented
    // delegate members) and [UnmanagedCallersOnly] methods.
    internal static bool Preparable(MethodBase method) {
        if (method.IsAbstract || method.ContainsGenericParameters) return false;
        if ((method.Attributes & MethodAttributes.PinvokeImpl) != 0) return false;
        var flags = method.MethodImplementationFlags;
        if ((flags & MethodImplAttributes.CodeTypeMask) != MethodImplAttributes.IL || (flags & MethodImplAttributes.InternalCall) != 0) return false;
        foreach (var attribute in method.CustomAttributes)
            if (attribute.AttributeType.FullName == "System.Runtime.InteropServices.UnmanagedCallersOnlyAttribute") return false;
        return true;
    }

    // Never throws. The token is checked between methods, so cancel stops it after the current one.
    internal static Result Run(Assembly assembly, CancellationToken token) {
        var started = Stopwatch.GetTimestamp();
        int prepared = 0, failed = 0, total = 0;
        try {
            foreach (var method in Methods(assembly)) {
                if (token.IsCancellationRequested) return new(prepared, failed, total, Elapsed(started), true);
                total++;
                try { RuntimeHelpers.PrepareMethod(method.MethodHandle); prepared++; } catch (Exception) { failed++; }
            }
        } catch (Exception) {
            // Enumeration itself failed; whatever was compiled stays compiled.
        }
        return new(prepared, failed, total, Elapsed(started), false);
    }

    // 0.0.121 item 4: after the pre-JIT, the same worker loads the sheets the first Hunt read needs. Lumina's sheet cache and
    // dat reads are safe for concurrent readers on any thread (handoffs\plugin\LUMINA-THREAD-SAFETY-0121.md, from the IL).
    // Never throws. The token is checked before each step; a canceled run returns at once and reports nothing.
    internal readonly record struct WarmStep(string Name, Action Load);
    internal readonly record struct WarmResult(string Steps, long ElapsedMilliseconds, int Failed, bool Canceled);

    internal static WarmResult WarmUp(IReadOnlyList<WarmStep> steps, CancellationToken token) {
        var started = Stopwatch.GetTimestamp();
        var parts = new List<string>(steps.Count);
        var failed = 0;
        foreach (var step in steps) {
            if (token.IsCancellationRequested) return new("", Elapsed(started), failed, true);
            var one = Stopwatch.GetTimestamp();
            var ok = true;
            try { step.Load(); } catch (Exception) { ok = false; failed++; }
            parts.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{step.Name} {Elapsed(one)}{(ok ? "" : " failed")}"));
        }
        return new(string.Join(", ", parts), Elapsed(started), failed, false);
    }

    private static long Elapsed(long started) => (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
}
