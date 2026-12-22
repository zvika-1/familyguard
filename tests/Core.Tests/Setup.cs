using System.Runtime.CompilerServices;
static class Setup { [ModuleInitializer] public static void Fast() => FamilyGuard.Core.Passwords.Iterations = 1000; }
