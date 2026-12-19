// Development tooling only. No patched compiler is shipped in ServiceCenter.
// Workaround: https://github.com/microsoft/microsoft-ui-xaml/issues/11157
using Mono.Cecil;

if (args.Length != 2) throw new ArgumentException("Expected input and separate output compiler paths.");
string input = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]);
if (input.Equals(output, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Keep the original package unchanged.");
using var assembly = AssemblyDefinition.ReadAssembly(input);
const string oldName = "Microsoft.Windows.UI.Xaml.Build.Tasks.ErrorMessages.resources";
const string newName = "Microsoft.UI.Xaml.Markup.Compiler.ErrorMessages.resources";
var resource = assembly.MainModule.Resources.OfType<EmbeddedResource>().Single(x => x.Name == oldName);
if (!assembly.MainModule.Resources.Any(x => x.Name == newName))
    assembly.MainModule.Resources.Add(new EmbeddedResource(newName, resource.Attributes, resource.GetResourceData()));
assembly.Write(output);
using var check = AssemblyDefinition.ReadAssembly(output);
if (!check.MainModule.Resources.Any(x => x.Name == newName)) throw new InvalidDataException("Resource alias was not written.");
Console.WriteLine("Added missing diagnostic resource alias; original resources and compiler code retained.");
