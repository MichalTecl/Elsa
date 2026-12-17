namespace Elsa.Commerce.Core.Warehouse
{
    /// <summary>
    /// Volano v ramci transakce mazani sarze, tesne pred smazanim (napr. pro odstraneni referenci na sarzi z jinych modulu).
    /// Implementace se registruji pres setup.For<X>().Use<X>() a sbiraji pres Collect.
    /// </summary>
    public interface IMaterialBatchDeletionHandler
    {
        void OnBatchDeleting(int batchId);
    }
}
