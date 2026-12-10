using Robowire;

namespace Elsa.Jobs.NightlyShells
{
    public class NightlyShellsRegistry : IRobowireRegistry
    {
        public void Setup(IContainerSetup setup)
        {
            setup.For<ShellScriptRunner>().Use<ShellScriptRunner>();
            setup.For<NightlyShellsJob>().Use<NightlyShellsJob>();
        }
    }
}
