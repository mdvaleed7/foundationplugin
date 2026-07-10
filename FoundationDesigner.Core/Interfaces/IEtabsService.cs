using System;
using System.Collections.Generic;

namespace FoundationDesigner.Core.Interfaces
{
    public interface IEtabsService
    {
        bool Connect();
        List<string> GetLoadCombinations();
        List<string> GetMaterials();
        // Add more methods as needed (reactions, columns, etc.)
    }
}
