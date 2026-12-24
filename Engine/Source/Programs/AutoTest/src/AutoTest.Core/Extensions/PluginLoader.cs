using System.Reflection;
using System.Runtime.Loader;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;

namespace AutoTest.Core.Extensions;

/// <summary>Loads opt-in extension assemblies and invokes every <see cref="IAutoTestExtension"/> they export.</summary>
public static class PluginLoader
{
    private static readonly object ProbeLock = new();
    private static readonly HashSet<string> ProbeDirectories = new(StringComparer.OrdinalIgnoreCase);
    private static bool _resolverAttached;

    public static void LoadForPlan(TestPlan plan, ExtensionRegistry registry)
    {
        if (plan.Settings.Plugins.Count == 0) return;
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string configuredPath in plan.Settings.Plugins)
        {
            string fullPath = Path.GetFullPath(Path.IsPathRooted(configuredPath)
                ? configuredPath
                : Path.Combine(plan.ConfigDirectory, configuredPath));
            if (!seenPaths.Add(fullPath))
                throw new ConfigurationException($"Plugin '{configuredPath}' is listed more than once.");
            if (!File.Exists(fullPath))
                throw new ConfigurationException($"Plugin assembly not found: {fullPath}");
            EnsureDependencyProbe(fullPath);
            LoadAssembly(fullPath, registry, seenNames);
        }
    }

    /// <summary>Lets a plugin resolve its own private dependencies that sit beside its DLL.</summary>
    private static void EnsureDependencyProbe(string pluginPath)
    {
        string? directory = Path.GetDirectoryName(pluginPath);
        if (string.IsNullOrEmpty(directory)) return;
        lock (ProbeLock)
        {
            ProbeDirectories.Add(directory);
            if (_resolverAttached) return;
            AssemblyLoadContext.Default.Resolving += ResolvePluginDependency;
            _resolverAttached = true;
        }
    }

    private static Assembly? ResolvePluginDependency(AssemblyLoadContext context, AssemblyName name)
    {
        if (string.IsNullOrEmpty(name.Name)) return null;
        string[] directories;
        lock (ProbeLock) directories = ProbeDirectories.ToArray();
        foreach (string directory in directories)
        {
            string candidate = Path.Combine(directory, name.Name + ".dll");
            if (!File.Exists(candidate)) continue;
            try
            {
                return context.LoadFromAssemblyPath(candidate);
            }
            catch (Exception exception) when (exception is BadImageFormatException or FileLoadException or FileNotFoundException)
            {
                // Try another probe directory before giving the runtime its normal failure.
            }
        }
        return null;
    }

    private static void LoadAssembly(string fullPath, ExtensionRegistry registry, HashSet<string> seenNames)
    {
        Assembly assembly;
        try
        {
            assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(fullPath);
        }
        catch (Exception exception) when (exception is BadImageFormatException or FileLoadException or FileNotFoundException or IOException)
        {
            throw new ConfigurationException($"Cannot load plugin assembly '{fullPath}': {exception.Message}", exception);
        }

        Type[] exportedTypes;
        try
        {
            exportedTypes = assembly.GetExportedTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            string details = string.Join("; ", exception.LoaderExceptions.Where(error => error is not null).Select(error => error!.Message));
            throw new ConfigurationException($"Cannot inspect plugin assembly '{fullPath}': {details}", exception);
        }

        Type[] extensionTypes = exportedTypes
            .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(IAutoTestExtension).IsAssignableFrom(type))
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .ToArray();
        if (extensionTypes.Length == 0)
            throw new ConfigurationException($"Plugin assembly '{fullPath}' exports no implementation of {nameof(IAutoTestExtension)}.");

        foreach (Type extensionType in extensionTypes)
        {
            IAutoTestExtension extension;
            try
            {
                extension = (IAutoTestExtension)(Activator.CreateInstance(extensionType)
                    ?? throw new InvalidOperationException("The extension constructor returned null."));
            }
            catch (Exception exception)
            {
                throw new ConfigurationException($"Cannot create extension '{extensionType.FullName}': {exception.InnerException?.Message ?? exception.Message}", exception);
            }

            string name = string.IsNullOrWhiteSpace(extension.Name) ? extensionType.FullName ?? extensionType.Name : extension.Name;
            if (!seenNames.Add(name))
                throw new ConfigurationException($"Extension name '{name}' is declared more than once.");
            try
            {
                extension.Register(registry);
            }
            catch (Exception exception)
            {
                throw new ConfigurationException($"Extension '{name}' could not register its components: {exception.Message}", exception);
            }
        }
    }
}
