using Elsa.Apps.ProductionService.Recipes;
using Elsa.Apps.ProductionService.Service;
using Elsa.Apps.ProductionService.Service.BulkProduction;
using Robowire;

namespace Elsa.Apps.ProductionService
{
    public class Registry : IRobowireRegistry
    {
        public void Setup(IContainerSetup setup)
        {
            setup.For<IProductionService>().Use<Service.ProductionService>();
            setup.For<IRecipeService>().Use<RecipeService>();
            setup.For<IBulkProductionService>().Use<BulkProductionService>();
        }
    }
}
