// Finds what a build of the plugin calls and a Jellyfin does not have, before a server does (#247).
//
//   dotnet run --project scripts/abi-check -p:JellyfinTarget=jf12 -- PLUGIN JELLYFIN [KEPT...]
//
// PLUGIN is the unpacked zip and JELLYFIN the /jellyfin folder of an image, which holds everything
// a plugin resolves against. KEPT names methods the plugin keeps for another Jellyfin and never
// calls on this one.
//
// The plugin is loaded the way Jellyfin loads it, and the JIT compiles each of its methods. One
// that names a type or a member this Jellyfin does not have fails with the message the server
// would log the first time it ran it. Nothing is run, static constructors included.
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

var (pluginFolder, jellyfinFolder, kept) = (Path.GetFullPath(args[0]), Path.GetFullPath(args[1]), args[2..]);
var plugin = new PluginContext(pluginFolder, new JellyfinContext(jellyfinFolder));
var failures = new SortedSet<string>(StringComparer.Ordinal);
int compiled = 0, skipped = 0;

foreach (var assembly in Directory.GetFiles(pluginFolder, "*.dll", SearchOption.AllDirectories).Select(plugin.LoadFromAssemblyPath))
{
    Type[] types;
    try
    {
        types = assembly.GetTypes();
    }
    catch (ReflectionTypeLoadException e)
    {
        failures.UnionWith(e.LoaderExceptions.OfType<Exception>().Select(one => $"{assembly.GetName().Name}: {one.Message}"));
        types = [.. e.Types.OfType<Type>()];
    }

    foreach (var type in types)
    {
        MethodBase[] methods;
        try
        {
            methods = [.. type.GetMethods(All), .. type.GetConstructors(All)];
        }
        catch (Exception e)
        {
            failures.Add($"{type.FullName}: {e.Message}");
            continue;
        }

        foreach (var method in methods.Where(HasCode))
        {
            Type[] generic = [
                .. type.IsGenericTypeDefinition ? type.GetGenericArguments() : [],
                .. method.IsGenericMethodDefinition ? method.GetGenericArguments() : []];
            try
            {
                RuntimeHelpers.PrepareMethod(method.MethodHandle, generic.Length == 0 ? null : [.. generic.Select(Argument)]);
                compiled++;
            }
            // Only where a type had to be guessed: elsewhere, a broken constraint is this Jellyfin's.
            catch (Exception e) when (generic.Length > 0 && (e is ArgumentException or System.Security.VerificationException
                || (e is TypeLoadException && e.Message.Contains("violates the constraint", StringComparison.Ordinal))))
            {
                skipped++;
            }
            catch (Exception e)
            {
                var name = $"{type.FullName}.{method.Name}";
                if (kept.Any(one => name.EndsWith(one, StringComparison.Ordinal)))
                {
                    Console.WriteLine($"kept for another Jellyfin: {name}");
                }
                else
                {
                    failures.Add($"{name}: {e.GetType().Name}: {e.Message}");
                }
            }
        }
    }
}

Console.WriteLine($"{compiled} methods compiled, {skipped} generic ones skipped, {failures.Count} that this Jellyfin breaks");
foreach (var failure in failures)
{
    Console.WriteLine($"::error::{failure}");
}

// A folder with nothing in it would pass otherwise.
return failures.Count == 0 && compiled > 1000 ? 0 : 1;

static bool HasCode(MethodBase method) =>
    !method.IsAbstract
    && (method.Attributes & MethodAttributes.PinvokeImpl) == 0
    && (method.MethodImplementationFlags & (MethodImplAttributes.InternalCall | MethodImplAttributes.Runtime)) == 0;

// What a generic one is compiled over: the class its constraint names, or object, whose code every
// reference type shares. One whose constraints this does not meet is counted as skipped.
static RuntimeTypeHandle Argument(Type parameter)
{
    if ((parameter.GenericParameterAttributes & GenericParameterAttributes.NotNullableValueTypeConstraint) != 0)
    {
        return typeof(int).TypeHandle;
    }

    var named = parameter.GetGenericParameterConstraints().FirstOrDefault(one => !one.IsInterface && !one.ContainsGenericParameters);
    return (named ?? typeof(object)).TypeHandle;
}

// Jellyfin's own assemblies. Those of .NET and ASP.NET Core, which its folder carries too, stay the
// ones this process runs on: they cannot be loaded twice.
internal sealed class JellyfinContext(string folder) : AssemblyLoadContext("jellyfin")
{
    private static readonly HashSet<string?> _running = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.OrdinalIgnoreCase);

    protected override Assembly? Load(AssemblyName name)
    {
        var path = Path.Combine(folder, name.Name + ".dll");
        return !_running.Contains(name.Name) && File.Exists(path) ? LoadFromAssemblyPath(path) : null;
    }
}

// As Jellyfin's PluginLoadContext: a DLL in the plugin's folder first, then Jellyfin's.
internal sealed class PluginContext(string folder, JellyfinContext jellyfin) : AssemblyLoadContext("plugin")
{
    protected override Assembly? Load(AssemblyName name)
    {
        var path = Path.Combine(folder, name.Name + ".dll");
        return File.Exists(path) ? LoadFromAssemblyPath(path) : jellyfin.LoadFromAssemblyName(name);
    }
}
