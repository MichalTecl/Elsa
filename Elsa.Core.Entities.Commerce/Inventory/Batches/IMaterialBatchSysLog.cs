using Elsa.Core.Entities.Commerce.Common;
using RobOrm.Core;
using RobOrm.SqlServer.Attributes;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Elsa.Core.Entities.Commerce.Inventory.Batches
{
    [Entity]
    public interface IMaterialBatchSysLog : IIntIdEntity, IHasAuthor
    {
        int BatchId { get; set; }

        IMaterialBatch Batch { get; }

        DateTime EventDt { get; set; }

        [NVarchar(NVarchar.Max, false)]
        string Text { get; set; }
    }
}
