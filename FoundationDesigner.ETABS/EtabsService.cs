using FoundationDesigner.Core.Interfaces;
using System;
using System.Collections.Generic;

namespace FoundationDesigner.ETABS
{
    public class EtabsService : IEtabsService
    {
        private bool _isConnected = false;

        public bool Connect()
        {
            // In a real implementation, this would connect to the active ETABS instance
            // using CSiAPIv1.cOAPI myHelper = new CSiAPIv1.cHelper();
            // cSapModel sapModel = myHelper.GetObject("CSI.ETABS.API.ETABSObject").SapModel;
            _isConnected = true;
            return _isConnected;
        }

        public List<string> GetLoadCombinations()
        {
            if (!_isConnected) throw new InvalidOperationException("Not connected to ETABS.");
            
            // Mock data
            return new List<string> { "DL", "DL+LL", "1.5(DL+LL)", "1.2(DL+LL+EQX)" };
        }

        public List<string> GetMaterials()
        {
            if (!_isConnected) throw new InvalidOperationException("Not connected to ETABS.");

            // Mock data
            return new List<string> { "M20", "M25", "M30", "Fe415", "Fe500" };
        }
    }
}
