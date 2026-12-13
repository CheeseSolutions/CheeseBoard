using System.Reflection;
using CheeseBoard.Core;

if (args is ["--version"])
{
    Console.WriteLine(typeof(Greeting).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
    return 0;
}
Console.WriteLine(Greeting.For(args.Length > 0 ? args[0] : ""));
return 0;
