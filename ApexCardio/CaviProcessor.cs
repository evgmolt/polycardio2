using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Polycardio2
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;

    public enum BodySide
    {
        Left,
        Right
    }



    public static class CaviProcessor
    {
        private const double SamplingRateHz = 125.0;
        // Перевод плотности крови (1.05 г/мл = 1050 кг/м³) и давления (1 мм рт. ст. = 133.322 Па) в систему СИ
        private const double UnitConversionFactor = 1050.0 / 133.322;

        /// <summary>
        /// Вычисляет haPWV-R, CAVI-R, haPWV-T и CAVI-T для выбранной стороны на основе DataArrays.
        /// </summary>
        public static CaviMeasurementResult CalculateCavi(
            DataArrays data,
            BodySide side,
            double patientHeightCm,
            int validSamplesCount = 0)
        {
            if (data == null)
                throw new ArgumentNullException(nameof(data));

            if (patientHeightCm <= 50 || patientHeightCm > 250)
                throw new ArgumentOutOfRangeException(nameof(patientHeightCm), "Рост пациента должен быть в сантиметрах (например, 180).");

            // 1. Артериальное давление на плече (NIBP1 — левая сторона, NIBP3 — правая сторона)
            double syst = side == BodySide.Left ? data.NIBP1_Syst : data.NIBP3_Syst;
            double diast = side == BodySide.Left ? data.NIBP1_Diast : data.NIBP3_Diast;

            if (syst <= diast || diast <= 0)
                return new CaviMeasurementResult { Side = side };

            // 2. Каналы сфигмограммы для выбранной стороны
            int[] rawHand = side == BodySide.Left ? data.SphigmoLeftHandArray : data.SphigmoRightHandArray;
            int[] rawLeg = side == BodySide.Left ? data.SphigmoLeftLegArray : data.SphigmoRightLegArray;

            if (rawHand == null || rawLeg == null)
                return new CaviMeasurementResult { Side = side };

            int length = validSamplesCount > 0
                ? Math.Min(validSamplesCount, Math.Min(rawHand.Length, rawLeg.Length))
                : Math.Min(rawHand.Length, rawLeg.Length);

            if (length < 250 || !HasSignalActivity(rawHand, length) || !HasSignalActivity(rawLeg, length))
                return new CaviMeasurementResult { Side = side };

            // 3. Предварительное сглаживание без фазового сдвига
            double[] handSmooth = SmoothSignal(rawHand, length);
            double[] legSmooth = SmoothSignal(rawLeg, length);

            // 4. R-пики ЭКГ (из готового RArray или по ECG1Array)
            List<int> rPeaks = GetRPeaks(data, length);
            if (rPeaks.Count < 2)
                return new CaviMeasurementResult { Side = side };

            // 5. Анализ каждого сердечного цикла
            var tbaListMs = new List<double>();
            var tpRListMs = new List<double>();
            var tpTListMs = new List<double>();

            if (data.PPGRArray != null)
                Array.Clear(data.PPGRArray, 0, data.PPGRArray.Length);

            int ppgWriteIdx = 0;

            for (int i = 0; i < rPeaks.Count - 1; i++)
            {
                int cycleStart = rPeaks[i];
                int cycleEnd = rPeaks[i + 1];

                // Фильтр ЧСС: отсеиваем R-R интервалы короче 0.35 с и длиннее 2.0 с
                int rrSamples = cycleEnd - cycleStart;
                if (rrSamples < 44 || rrSamples > 250)
                    continue;

                // Точки начала подъёма пульсовой волны на плече и на лодыжке
                double handFootIdx = FindSubsamplePulseFoot(handSmooth, cycleStart, cycleEnd);
                double legFootIdx = FindSubsamplePulseFoot(legSmooth, cycleStart, cycleEnd);

                if (handFootIdx <= cycleStart || legFootIdx <= handFootIdx)
                    continue;

                double tbaMs = ((legFootIdx - handFootIdx) / SamplingRateHz) * 1000.0;

                // Физиологически корректное окно Tba (плечо -> лодыжка): 30–250 мс
                if (tbaMs < 30.0 || tbaMs > 250.0)
                    continue;

                tbaListMs.Add(tbaMs);

                if (data.PPGRArray != null && ppgWriteIdx < data.PPGRArray.Length)
                {
                    data.PPGRArray[ppgWriteIdx++] = (int)Math.Round(handFootIdx);
                }

                // Характерные точки ЭКГ: начало зубца R и конец зубца T
                if (data.ECG1Array != null && data.ECG1Array.Length >= length)
                {
                    int prevLimit = i > 0 ? rPeaks[i - 1] : 0;
                    int rOnsetIdx = FindROnset(data.ECG1Array, cycleStart, prevLimit);
                    int tEndIdx = FindTEnd(data.ECG1Array, cycleStart, cycleEnd);

                    // tp для haPWV-R: время от начала зубца R до начала подъёма волны на плече
                    if (handFootIdx > rOnsetIdx)
                    {
                        double tpRMs = ((handFootIdx - rOnsetIdx) / SamplingRateHz) * 1000.0;
                        if (tpRMs >= 50.0 && tpRMs <= 450.0)
                            tpRListMs.Add(tpRMs);
                    }

                    // tp для haPWV-T: время между концом зубца T и началом подъёма волны на плече
                    if (tEndIdx > 0)
                    {
                        double tpTMs = (Math.Abs(handFootIdx - tEndIdx) / SamplingRateHz) * 1000.0;
                        if (tpTMs >= 5.0 && tpTMs <= 450.0)
                            tpTListMs.Add(tpTMs);
                    }
                }
            }

            if (tbaListMs.Count == 0)
                return new CaviMeasurementResult { Side = side };

            // 6. Очищенные средние значения временных интервалов (мс)
            double meanTbaMs = CalculateTrimmedMean(tbaListMs);
            double meanTpRMs = tpRListMs.Count > 0 ? CalculateTrimmedMean(tpRListMs) : 0;
            double meanTpTMs = tpTListMs.Count > 0 ? CalculateTrimmedMean(tpTListMs) : 0;

            // 7. Расстояния от сердца до лодыжки La и до плеча Lb (в сантиметрах)
            double laCm = 0.8129 * patientHeightCm + 12.328;
            double lbCm = 0.2195 * patientHeightCm - 2.0734;

            // 8. Расчёт baPWV = ((La - Lb) / Δt) * 10 (перевод см/мс в м/с)
            double baPwv = ((laCm - lbCm) / meanTbaMs) * 10.0;

            // 9. Расчёт haPWV-R, CAVI-R и haPWV-T, CAVI-T
            double haPwvR = meanTpRMs > 0 ? (laCm / (meanTpRMs + meanTbaMs)) * 10.0 : 0;
            var (caviR, haBetaR) = haPwvR > 0 ? ComputeCaviFormula(syst, diast, haPwvR) : (0, 0);

            double haPwvT = meanTpTMs > 0 ? (laCm / (meanTpTMs + meanTbaMs)) * 10.0 : 0;
            var (caviT, haBetaT) = haPwvT > 0 ? ComputeCaviFormula(syst, diast, haPwvT) : (0, 0);

            return new CaviMeasurementResult
            {
                Side = side,
                BaPwv = Math.Round(baPwv, 2),
                HaPwvR = Math.Round(haPwvR, 2),
                HaBetaR = Math.Round(haBetaR, 2),
                CaviR = Math.Round(caviR, 2),
                HaPwvT = Math.Round(haPwvT, 2),
                HaBetaT = Math.Round(haBetaT, 2),
                CaviT = Math.Round(caviT, 2),
                MeanTbaMs = Math.Round(meanTbaMs, 1),
                MeanTpRMs = Math.Round(meanTpRMs, 1),
                MeanTpTMs = Math.Round(meanTpTMs, 1),
                ValidBeatsCount = tbaListMs.Count
            };
        }



        //// <summary>
        /// Вычисляет показатель жёсткости haβ и итоговый индекс CAVI по выбранной скорости haPWV:
        /// haβ = ln(Ps / Pd) * (2ρ / ΔP) * haPWV²
        /// CAVI = a * haβ + b
        /// </summary>
        private static (double Cavi, double HaBeta) ComputeCaviFormula(double sbp, double dbp, double haPwv)
        {
            double deltaP = sbp - dbp;
            double haBeta = Math.Log(sbp / dbp) * (2.0 * UnitConversionFactor / deltaP) * (haPwv * haPwv);

            double a, b;
            if (haBeta < 7.34875)
            {
                a = 0.850;
                b = 0.695;
            }
            else if (haBeta < 10.30372)
            {
                a = 0.658;
                b = 2.103;
            }
            else
            {
                a = 0.432;
                b = 4.441;
            }

            return (a * haBeta + b, haBeta);
        }


        /// <summary>
        /// Поиск начала подъёма пульсовой волны (foot) с субдискретной точностью
        /// методом параболической интерполяции максимума 2-й производной.
        /// </summary>
        private static double FindSubsamplePulseFoot(double[] signal, int startIdx, int endIdx)
        {
            int peakIdx = startIdx;
            double maxVal = double.MinValue;
            for (int i = startIdx + 3; i < endIdx - 2; i++)
            {
                if (signal[i] > maxVal)
                {
                    maxVal = signal[i];
                    peakIdx = i;
                }
            }

            int searchStart = Math.Max(startIdx + 2, peakIdx - (int)(0.35 * SamplingRateHz));
            int bestIdx = -1;
            double maxD2 = double.MinValue;

            for (int i = searchStart; i < peakIdx - 1; i++)
            {
                double d2 = signal[i + 1] - 2.0 * signal[i] + signal[i - 1];
                if (d2 > maxD2)
                {
                    maxD2 = d2;
                    bestIdx = i;
                }
            }

            if (bestIdx <= searchStart || bestIdx >= peakIdx - 2)
                return bestIdx;

            double y0 = signal[bestIdx] - 2.0 * signal[bestIdx - 1] + signal[bestIdx - 2];
            double y1 = maxD2;
            double y2 = signal[bestIdx + 2] - 2.0 * signal[bestIdx + 1] + signal[bestIdx];

            double denom = 2.0 * (y0 - 2.0 * y1 + y2);
            if (Math.Abs(denom) > 1e-6)
            {
                double delta = (y0 - y2) / denom;
                if (Math.Abs(delta) <= 1.0)
                    return bestIdx + delta;
            }

            return bestIdx;
        }

        /// <summary>
        /// Поиск начала зубца R (основания комплекса QRS) перед R-пиком.
        /// </summary>
        private static int FindROnset(int[] ecg, int rPeakIdx, int minStartIdx)
        {
            int searchStart = Math.Max(minStartIdx, rPeakIdx - (int)(0.06 * SamplingRateHz));
            int onsetIdx = rPeakIdx;
            int minVal = ecg[rPeakIdx];

            for (int i = rPeakIdx - 1; i >= searchStart; i--)
            {
                if (ecg[i] <= minVal)
                {
                    minVal = ecg[i];
                    onsetIdx = i;
                }
                else if (ecg[i] > minVal + 200)
                {
                    break;
                }
            }

            return onsetIdx;
        }
        /// <summary>
        /// Поиск конца зубца T на ЭКГ методом касательной к нисходящему фронту до изолинии.
        /// </summary>
        private static int FindTEnd(int[] ecg, int rPeakIdx, int cycleEndIdx)
        {
            int tSearchStart = rPeakIdx + (int)(0.12 * SamplingRateHz);
            int tSearchEnd = Math.Min(cycleEndIdx - (int)(0.08 * SamplingRateHz), rPeakIdx + (int)(0.38 * SamplingRateHz));

            if (tSearchEnd <= tSearchStart)
                return -1;

            int baselineIdx = Math.Max(0, rPeakIdx - (int)(0.08 * SamplingRateHz));
            int baseline = ecg[baselineIdx];

            int tPeakIdx = tSearchStart;
            int maxDev = 0;

            for (int i = tSearchStart; i < tSearchEnd; i++)
            {
                int dev = Math.Abs(ecg[i] - baseline);
                if (dev > maxDev)
                {
                    maxDev = dev;
                    tPeakIdx = i;
                }
            }

            // Если выраженного зубца T нет (шум на изолинии) — возвращаем -1
            if (maxDev < 300)
                return -1;

            int fallEnd = Math.Min(cycleEndIdx - 2, tPeakIdx + (int)(0.16 * SamplingRateHz));
            int maxSlopeIdx = tPeakIdx;
            double maxSlope = 0;

            for (int i = tPeakIdx; i < fallEnd; i++)
            {
                double slope = Math.Abs(ecg[i + 1] - ecg[i]);
                if (slope > maxSlope)
                {
                    maxSlope = slope;
                    maxSlopeIdx = i;
                }
            }

            if (maxSlope < 1e-3)
                return tPeakIdx + (int)(0.08 * SamplingRateHz);

            double distToBaseline = Math.Abs(ecg[maxSlopeIdx] - baseline);
            int offsetSamples = (int)Math.Round(distToBaseline / maxSlope);
            return Math.Min(cycleEndIdx - 1, maxSlopeIdx + offsetSamples);
        }


        /// <summary>
        /// Извлекает R-пики из data.RArray или вычисляет их по data.ECG1Array.
        /// </summary>
        private static List<int> GetRPeaks(DataArrays data, int maxLength)
        {
            var peaks = new List<int>();

            if (data.RArray != null && data.RInd > 1)
            {
                int count = Math.Min(data.RInd, data.RArray.Length);
                for (int i = 0; i < count; i++)
                {
                    if (data.RArray[i] > 0 && data.RArray[i] < maxLength)
                        peaks.Add(data.RArray[i]);
                }
                if (peaks.Count >= 2)
                    return peaks;
            }

            peaks.Clear();
            if (data.ECG1Array == null || data.ECG1Array.Length < maxLength)
                return peaks;

            double sum = 0;
            double max = double.MinValue;
            for (int i = 0; i < maxLength; i++)
            {
                double v = data.ECG1Array[i];
                sum += v;
                if (v > max) max = v;
            }

            double mean = sum / maxLength;
            double threshold = mean + (max - mean) * 0.55;
            int refractorySamples = (int)(0.30 * SamplingRateHz);

            for (int i = 1; i < maxLength - 1; i++)
            {
                int val = data.ECG1Array[i];
                if (val > threshold && val >= data.ECG1Array[i - 1] && val > data.ECG1Array[i + 1])
                {
                    if (peaks.Count == 0 || (i - peaks[^1]) > refractorySamples)
                    {
                        peaks.Add(i);
                    }
                    else if (val > data.ECG1Array[peaks[^1]])
                    {
                        peaks[^1] = i;
                    }
                }
            }

            return peaks;
        }

        private static double[] SmoothSignal(int[] source, int length)
        {
            double[] result = new double[length];
            result[0] = source[0];
            result[length - 1] = source[length - 1];

            for (int i = 1; i < length - 1; i++)
            {
                result[i] = 0.25 * source[i - 1] + 0.50 * source[i] + 0.25 * source[i + 1];
            }
            return result;
        }

        private static double CalculateTrimmedMean(List<double> values)
        {
            if (values.Count < 4)
                return values.Average();

            var sorted = values.OrderBy(v => v).ToList();
            int trim = (int)(sorted.Count * 0.15);
            return sorted.Skip(trim).Take(sorted.Count - 2 * trim).Average();
        }

        private static bool HasSignalActivity(int[] signal, int length)
        {
            int min = signal[0];
            int max = signal[0];

            for (int i = 1; i < length; i++)
            {
                if (signal[i] < min) min = signal[i];
                if (signal[i] > max) max = signal[i];
            }

            return (max - min) > 500;
        }
    }
}

