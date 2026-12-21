using FoundationDesigner.Core.Interfaces;
using System;
using System.Collections.Generic;

namespace FoundationDesigner.ETABS
{
    /// <summary>
    /// Offline demo data provider. Does NOT connect to a live ETABS COM session;
    /// callers must inspect <see cref="IsDemoData"/> and never present mock data as imported ETABS reactions.
    /// </summary>
    public class EtabsService : IEtabsService
    {
        private bool _isConnected = false;

        public bool IsDemoData => true;
        public string DataOrigin => "DEMO — Offline mock provider (no live ETABS COM connection)";

        public bool Connect()
        {
            _isConnected = true;
            return _isConnected;
        }

        public List<string> GetLoadCombinations()
        {
            if (!_isConnected) throw new InvalidOperationException("Not connected to demo provider.");

            return new List<string> { "DL", "DL+LL", "1.5(DL+LL)", "1.2(DL+LL+EQX)" };
        }

        public List<string> GetMaterials()
        {
            if (!_isConnected) throw new InvalidOperationException("Not connected to demo provider.");

            return new List<string> { "M20", "M25", "M30", "Fe415", "Fe500" };
        }
    }
}
