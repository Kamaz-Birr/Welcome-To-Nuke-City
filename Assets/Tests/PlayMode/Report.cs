using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using UnityEngine;

namespace NukeCity.Tests
{
    /// <summary>
    /// The PASS/FAIL table the tests print: every number with the range it has
    /// to fall in, so a failing run shows what moved and by how much. A test
    /// collects its checks, then calls <see cref="AssertAllPassed"/>.
    /// </summary>
    public class Report
    {
        readonly List<string> _lines = new List<string>();
        readonly string _title;

        public int Failures { get; private set; }

        public Report(string title)
        {
            _title = title;
        }

        public void Section(string title)
        {
            _lines.Add($"\n== {title} ==");
        }

        public void Info(string label, object value)
        {
            _lines.Add($"     {label,-48} {value}");
        }

        public void Check(string label, float value, float lo, float hi, string unit = "")
        {
            bool ok = value >= lo - 1e-6f && value <= hi + 1e-6f;
            if (!ok)
                Failures++;
            _lines.Add($"{(ok ? "PASS" : "FAIL")} {label,-48} {value,9:F3} {unit,-5} [{lo} .. {hi}]");
        }

        public void Expect(string label, bool ok)
        {
            if (!ok)
                Failures++;
            _lines.Add($"{(ok ? "PASS" : "FAIL")} {label}");
        }

        public override string ToString()
        {
            var sb = new StringBuilder();
            sb.AppendLine($"### {_title}");
            foreach (string line in _lines)
                sb.AppendLine(line);
            sb.AppendLine(Failures == 0 ? "PASSED: 0 failure(s)" : $"FAILED: {Failures} failure(s)");
            return sb.ToString();
        }

        public void AssertAllPassed()
        {
            string table = ToString();
            Debug.Log(table);
            Assert.AreEqual(0, Failures, table);
        }
    }
}
