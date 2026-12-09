using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Polycardio2
{
    public class CaviMeasurementResult
    {
        public BodySide Side { get; set; }

        // Плече-лодыжечная скорость пульсовой волны (baPWV, м/с)
        public double BaPwv { get; set; }


        // Основные показатели по зубцу R (haPWV-R и CAVI-R)
        public double HaPwvR { get; set; }
        public double HaBetaR { get; set; }
        public double CaviR { get; set; }

        // Основные показатели по зубцу T (haPWV-T и CAVI-T)
        public double HaPwvT { get; set; }
        public double HaBetaT { get; set; }
        public double CaviT { get; set; }

        // Вспомогательные временные параметры (мс)
        public double MeanTbaMs { get; set; }
        public double MeanTpRMs { get; set; }
        public double MeanTpTMs { get; set; }

        public int ValidBeatsCount { get; set; }
        public bool IsValid => ValidBeatsCount > 0 && (CaviR > 0 || CaviT > 0);
    }
}
