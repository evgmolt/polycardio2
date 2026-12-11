namespace Polycardio2
{
    public partial class FormResult : Form
    {
        string resultFileName;
        public FormResult(ApexConfig cfg, RecordInfo ri, CaviMeasurementResult caviLeft, CaviMeasurementResult caviRight)
        {
            InitializeComponent();
            string fileName = Path.GetFileNameWithoutExtension(ri.FileName) + "_result.txt";
            resultFileName = Path.Combine(cfg.DataDir, fileName);
            tbInfo.AppendText("Data file : " + ri.FileName + "\r\n");
            tbInfo.AppendText("Result file : " + resultFileName + "\r\n");
            tbInfo.AppendText("Sex : " + ri.Data.Sex.ToString() + "\r\n");
            tbInfo.AppendText("Age : " + ri.Data.Age.ToString() + "\r\n");
            tbInfo.AppendText("Height : " + ri.Data.Height.ToString() + "\r\n");
            AddCaviToTextBox(tbResultLeft, "Left", caviLeft);
            AddCaviToTextBox(tbResultRight, "Right", caviRight);

            AbiMeasurementResult abi = CalculateAbi(ri.Data.ABP1[0], ri.Data.ABP3[0], ri.Data.ABP2[0], ri.Data.ABP4[0]);
            tbResultLeft.AppendText("ABI : " + abi.LeftAbi.ToString());
            tbResultRight.AppendText("ABI : " + abi.RightAbi.ToString());
        }

        /// <summary>
        /// Вычисляет левый и правый лодыжечно-плечевые индексы (ABI) по значениям систолического АД.
        /// </summary>
        /// <param name="leftArmSbp">Систолическое АД на левой руке (например, data.NIBP1_Syst)</param>
        /// <param name="rightArmSbp">Систолическое АД на правой руке (например, data.NIBP2_Syst)</param>
        /// <param name="leftLegSbp">Систолическое АД на левой лодыжке (например, data.NIBP3_Syst)</param>
        /// <param name="rightLegSbp">Систолическое АД на правой лодыжке (например, data.NIBP4_Syst)</param>
        public static AbiMeasurementResult CalculateAbi(
            double leftArmSbp,
            double rightArmSbp,
            double leftLegSbp,
            double rightLegSbp)
        {
            // По клиническому стандарту в знаменатель берётся НАИВЫСШЕЕ систолическое давление из двух рук
            double maxArmSbp = Math.Max(leftArmSbp, rightArmSbp);

            if (maxArmSbp <= 0)
                return new AbiMeasurementResult();

            double leftAbi = leftLegSbp > 0 ? Math.Round(leftLegSbp / maxArmSbp, 2) : 0;
            double rightAbi = rightLegSbp > 0 ? Math.Round(rightLegSbp / maxArmSbp, 2) : 0;

            return new AbiMeasurementResult
            {
                LeftAbi = leftAbi,
                RightAbi = rightAbi,
                MaxArmSystolic = maxArmSbp
            };
        }

        private void AddCaviToTextBox(TextBox textBox, string title, CaviMeasurementResult cavi)
        {
            textBox.AppendText(title + "\r\n");
            textBox.AppendText("_____________\r\n");
            textBox.AppendText("\r\n");
            textBox.AppendText("CAVI-R : " + cavi.CaviR.ToString("F2") + "\r\n");
            textBox.AppendText("haβ-R : " + cavi.HaBetaR.ToString("F2") + "\r\n");
            textBox.AppendText("haPWV-R : " + cavi.HaPwvR.ToString("F2") + "\r\n");
            textBox.AppendText("\r\n");
            textBox.AppendText("CAVI-T : " + cavi.CaviT.ToString("F2") + "\r\n");
            textBox.AppendText("haβ-T : " + cavi.HaBetaT.ToString("F2") + "\r\n");
            textBox.AppendText("haPWV-T : " + cavi.HaPwvT.ToString("F2") + "\r\n");
            textBox.AppendText("\r\n");
            textBox.AppendText("baPWV : " + cavi.BaPwv.ToString("F2") + "\r\n");
            textBox.AppendText("\r\n");
        }

        private void butSave_Click(object sender, EventArgs e)
        {
            if (File.Exists(resultFileName)) File.Delete(resultFileName);
            File.AppendAllText(resultFileName, tbInfo.Text);
            File.AppendAllText(resultFileName, ("\r\n"));
            File.AppendAllText(resultFileName, tbResultLeft.Text);
            File.AppendAllText(resultFileName, ("\r\n"));
            File.AppendAllText(resultFileName, ("\r\n"));
            File.AppendAllText(resultFileName, tbResultRight.Text);
        }
    }
}
