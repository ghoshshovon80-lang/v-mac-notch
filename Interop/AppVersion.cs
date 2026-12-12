using System;
using System.Reflection;
using VNotch.Interop;

namespace VNotch.Services;

public static class AppVersion
{
    public static string Current { get; } = Resolve(
        typeof(AppVersion).Assembly.GetName().Version,
        typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    public static string UserAgent { get; } = $"V-Mac-Notch/{Current} (https://github.com/ghoshshovon80-lang/v-mac-notch)";

    internal static string Resolve(Version? assemblyVersion, string? informationalVersion) =>
        SecurityNative.ResolveAppVersion(assemblyVersion, informationalVersion);
}
