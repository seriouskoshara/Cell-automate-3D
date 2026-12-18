using System;
using System.Text;
using System.Text.RegularExpressions;

// Контрольное значение T06 по условию: дерево убывает, дым появляется, песок весь становится мокрым.
public static class GoldenTests
{
    public static void Run(StringBuilder sb, string raw)
    {
        // Контрольные значения массы не сравниваются строками: сохранение массы проверяют сами тесты
        // (T05, F6, C2, C3, S3, L3, R2, R3) по невязке учёта с допуском, а отсечение остатков minMass допустимо в пределах допуска.

        // T06: вероятностный тест (зерно случайное), проверяем по условию, а не по точным числам.
        // Разбираем исходный текст (запятые не заменяем).
        var m = Regex.Match(raw, @"дерево\s+(\d+)\s*->\s*(\d+)\s*,\s*пик дыма\s+(\d+)\s*,\s*песок\s+(\d+)\s*->\s*мокрого песка\s+(\d+)");
        if (!m.Success)
        {
            sb.AppendLine("FAIL T06: строка результата не найдена");
        }
        else
        {
            int w0 = int.Parse(m.Groups[1].Value), w1 = int.Parse(m.Groups[2].Value);
            int smoke = int.Parse(m.Groups[3].Value);
            int s0 = int.Parse(m.Groups[4].Value), wet = int.Parse(m.Groups[5].Value);
            bool ok = w1 < w0 && smoke > 0 && wet == s0;
            sb.AppendLine((ok ? "PASS" : "FAIL") + " T06 по условию: дерево " + w0 + "->" + w1 + " (< " + w0 + "), пик дыма " + smoke
                + " (> 0), песок " + s0 + " -> мокрого " + wet + " (равны)");
        }
    }
}
