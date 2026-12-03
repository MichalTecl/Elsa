using System.Collections.Generic;
using Elsa.Apps.ProductionService.Models.BulkProduction;

namespace Elsa.Apps.ProductionService.Service.BulkProduction
{
    public interface IBulkProductionService
    {
        IList<string> GetRecipeNames();

        IList<BulkProductionCandidate> GetCandidates(string recipeName);

        BulkProductionDiscardOptions GetDiscardOptions();

        void Produce(BulkProductionRequest request);
    }
}
