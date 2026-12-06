using System.Globalization;
using System;
using System.Collections.Generic;
using OdfKit.Core;
using OdfKit.DOM;
using OdfKit.Formula.AST;
using OdfKit.Spreadsheet;

namespace OdfKit.Formula;

/// <summary>
/// 統計內建公式函式處理常式（內部協作者）。
/// </summary>
internal static class FormulaStatisticalFunctionHandlers
{


    /// <summary>
    /// 將彙總結果轉為公式值；溢位或非數值一律回報 <see cref="OdfFormulaError.Num"/>。
    /// </summary>
    /// <remarks>
    /// 與數學運算子節點的收尾檢查一致。少了這層，<c>SUM(1e308, 1e308)</c> 會回傳
    /// <see cref="double.PositiveInfinity"/> 而非 <c>#NUM!</c>——同一份試算表裡 <c>A1+A2</c> 與
    /// <c>SUM(A1:A2)</c> 會對相同輸入給出不同結果。
    /// </remarks>
    private static object ToNumericResult(double value)
        => double.IsNaN(value) || double.IsInfinity(value)
            ? OdfFormulaError.Num
            : value;

    internal static object EvaluateSum(List<AstNode> arguments, IEvaluationContext context)
    {
        double sum = 0;
        foreach (var arg in arguments)
        {
            var val = arg.Evaluate(context);
            if (val is OdfFormulaError err)
                return err;

            if (val is object[,] matrix && FormulaNumericAggregation.TrySumMatrix(matrix, out double matrixSum))
            {
                sum += matrixSum;
                continue;
            }

            foreach (var innerVal in FormulaCoercion.FlattenValues(val))
            {
                if (FormulaCoercion.TryCoerceDouble(innerVal, out double d))
                {
                    sum += d;
                }
            }
        }
        return ToNumericResult(sum);
    }

    internal static object EvaluateAverage(List<AstNode> arguments, IEvaluationContext context)
    {
        double sum = 0;
        int count = 0;

        foreach (var arg in arguments)
        {
            var val = arg.Evaluate(context);
            if (val is OdfFormulaError err)
                return err;

            if (val is object[,] matrix && FormulaNumericAggregation.TryScanNumericMatrix(matrix, out var scan))
            {
                sum += scan.Sum;
                count += scan.Count;
                continue;
            }

            foreach (var innerVal in FormulaCoercion.FlattenValues(val))
            {
                if (FormulaCoercion.TryCoerceDouble(innerVal, out double d))
                {
                    sum += d;
                    count++;
                }
            }
        }

        return count == 0 ? OdfFormulaError.Div0 : ToNumericResult(sum / count);
    }

    internal static object EvaluateCount(List<AstNode> arguments, IEvaluationContext context)
    {
        int count = 0;
        foreach (var arg in arguments)
        {
            var val = arg.Evaluate(context);
            if (val is OdfFormulaError)
                continue;

            if (val is object[,] matrix && FormulaNumericAggregation.TryScanNumericMatrix(matrix, out var scan))
            {
                count += scan.Count;
                continue;
            }

            foreach (var innerVal in FormulaCoercion.FlattenValues(val))
            {
                if (innerVal is double || (innerVal is string s && double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out _)))
                {
                    count++;
                }
            }
        }
        return (double)count;
    }

    internal static object EvaluateSumIf(List<AstNode> arguments, IEvaluationContext context)
    {
        if (arguments.Count < 2 || arguments.Count > 3)
            return OdfFormulaError.Value;

        if (arguments[0] is not RangeReferenceNode rangeNode)
            return OdfFormulaError.Value;
        var range = rangeNode.Range;

        var criteriaVal = arguments[1].Evaluate(context);
        if (criteriaVal is OdfFormulaError err)
            return err;

        OdfCellRange sumRange = range;
        if (arguments.Count == 3)
        {
            if (arguments[2] is not RangeReferenceNode sumRangeNode)
                return OdfFormulaError.Value;
            sumRange = sumRangeNode.Range;
        }

        object[,] rangeValues = context.GetRangeValues(range);
        object[,] sumValues = context.GetRangeValues(sumRange);

        var criteria = new CriteriaMatcher(criteriaVal);
        if (criteria.TryGetNumericEqualityCriterion(out double numericCriterion) &&
            FormulaNumericAggregation.TrySumIfNumericEqual(rangeValues, sumValues, numericCriterion, out double fastSum))
        {
            return ToNumericResult(fastSum);
        }

        int rows = rangeValues.GetLength(0);
        int cols = rangeValues.GetLength(1);

        double sum = 0;

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                object cellVal = rangeValues[r, c];
                if (criteria.Matches(cellVal))
                {
                    if (r < sumValues.GetLength(0) && c < sumValues.GetLength(1))
                    {
                        object sumVal = sumValues[r, c];
                        if (FormulaCoercion.TryCoerceDouble(sumVal, out double num))
                        {
                            sum += num;
                        }
                    }
                }
            }
        }

        return ToNumericResult(sum);
    }

    internal static object EvaluateCountIf(List<AstNode> arguments, IEvaluationContext context)
    {
        if (arguments.Count != 2)
            return OdfFormulaError.Value;

        if (arguments[0] is not RangeReferenceNode rangeNode)
            return OdfFormulaError.Value;
        var range = rangeNode.Range;

        var criteriaVal = arguments[1].Evaluate(context);
        if (criteriaVal is OdfFormulaError err)
            return err;

        object[,] rangeValues = context.GetRangeValues(range);

        var criteria = new CriteriaMatcher(criteriaVal);
        if (criteria.TryGetNumericEqualityCriterion(out double numericCriterion) &&
            FormulaNumericAggregation.TryCountIfNumericEqual(rangeValues, numericCriterion, out int fastCount))
        {
            return (double)fastCount;
        }

        int rows = rangeValues.GetLength(0);
        int cols = rangeValues.GetLength(1);

        int count = 0;

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                if (criteria.Matches(rangeValues[r, c]))
                {
                    count++;
                }
            }
        }

        return (double)count;
    }



    internal static object EvaluateMax(List<AstNode> arguments, IEvaluationContext context)
    {
        double max = double.MinValue;
        bool hasNumber = false;
        foreach (var arg in arguments)
        {
            var val = arg.Evaluate(context);
            if (val is OdfFormulaError err)
                return err;

            if (val is object[,] matrix && FormulaNumericAggregation.TryMaxMatrix(matrix, out double matrixMax, out bool matrixHasNumber))
            {
                if (matrixHasNumber)
                {
                    if (matrixMax > max)
                        max = matrixMax;
                    hasNumber = true;
                }
                continue;
            }

            foreach (var innerVal in FormulaCoercion.FlattenValues(val))
            {
                if (FormulaCoercion.TryCoerceDouble(innerVal, out double d))
                {
                    if (d > max)
                        max = d;
                    hasNumber = true;
                }
            }
        }
        return hasNumber ? ToNumericResult(max) : 0.0;
    }

    internal static object EvaluateMin(List<AstNode> arguments, IEvaluationContext context)
    {
        double min = double.MaxValue;
        bool hasNumber = false;
        foreach (var arg in arguments)
        {
            var val = arg.Evaluate(context);
            if (val is OdfFormulaError err)
                return err;

            if (val is object[,] matrix && FormulaNumericAggregation.TryMinMatrix(matrix, out double matrixMin, out bool matrixHasNumber))
            {
                if (matrixHasNumber)
                {
                    if (matrixMin < min)
                        min = matrixMin;
                    hasNumber = true;
                }
                continue;
            }

            foreach (var innerVal in FormulaCoercion.FlattenValues(val))
            {
                if (FormulaCoercion.TryCoerceDouble(innerVal, out double d))
                {
                    if (d < min)
                        min = d;
                    hasNumber = true;
                }
            }
        }
        return hasNumber ? ToNumericResult(min) : 0.0;
    }



    internal static object EvaluateMedian(List<AstNode> arguments, IEvaluationContext context)
    {
        var nums = new List<double>();
        foreach (var arg in arguments)
        {
            var val = arg.Evaluate(context);
            if (val is OdfFormulaError err)
                return err;
            foreach (var item in FormulaCoercion.FlattenValues(val))
            {
                if (FormulaCoercion.TryCoerceDouble(item, out double d))
                {
                    nums.Add(d);
                }
            }
        }
        if (nums.Count == 0)
            return OdfFormulaError.Num;
        nums.Sort();
        int mid = nums.Count / 2;
        if (nums.Count % 2 != 0)
        {
            return ToNumericResult(nums[mid]);
        }
        else
        {
            return ToNumericResult((nums[mid - 1] + nums[mid]) / 2.0);
        }
    }

    internal static List<double> GetNumbers(List<AstNode> arguments, IEvaluationContext context, out object? error)
    {
        error = null;
        var nums = new List<double>();
        foreach (var arg in arguments)
        {
            var val = arg.Evaluate(context);
            if (val is OdfFormulaError err)
            {
                error = err;
                return nums;
            }
            foreach (var item in FormulaCoercion.FlattenValues(val))
            {
                if (FormulaCoercion.TryCoerceDouble(item, out double d))
                {
                    nums.Add(d);
                }
            }
        }
        return nums;
    }

    internal static object EvaluateStDev(List<AstNode> arguments, IEvaluationContext context)
    {
        var nums = GetNumbers(arguments, context, out var err);
        if (err != null)
            return err;
        if (nums.Count < 2)
            return OdfFormulaError.Div0;
        double avg = nums.Average();
        double sumSq = nums.Sum(d => (d - avg) * (d - avg));
        return ToNumericResult(Math.Sqrt(sumSq / (nums.Count - 1)));
    }

    internal static object EvaluateStDevP(List<AstNode> arguments, IEvaluationContext context)
    {
        var nums = GetNumbers(arguments, context, out var err);
        if (err != null)
            return err;
        if (nums.Count < 1)
            return OdfFormulaError.Div0;
        double avg = nums.Average();
        double sumSq = nums.Sum(d => (d - avg) * (d - avg));
        return ToNumericResult(Math.Sqrt(sumSq / nums.Count));
    }

    internal static object EvaluateVar(List<AstNode> arguments, IEvaluationContext context)
    {
        var nums = GetNumbers(arguments, context, out var err);
        if (err != null)
            return err;
        if (nums.Count < 2)
            return OdfFormulaError.Div0;
        double avg = nums.Average();
        double sumSq = nums.Sum(d => (d - avg) * (d - avg));
        return ToNumericResult(sumSq / (nums.Count - 1));
    }

    internal static object EvaluateVarP(List<AstNode> arguments, IEvaluationContext context)
    {
        var nums = GetNumbers(arguments, context, out var err);
        if (err != null)
            return err;
        if (nums.Count < 1)
            return OdfFormulaError.Div0;
        double avg = nums.Average();
        double sumSq = nums.Sum(d => (d - avg) * (d - avg));
        return ToNumericResult(sumSq / nums.Count);
    }

    internal static object EvaluateLarge(List<AstNode> arguments, IEvaluationContext context)
    {
        if (arguments.Count != 2)
            return OdfFormulaError.Value;
        var kVal = arguments[1].Evaluate(context);
        if (!FormulaCoercion.TryCoerceDouble(kVal, out double kD))
            return OdfFormulaError.Value;
        int k = (int)kD;

        var val = arguments[0].Evaluate(context);
        if (val is OdfFormulaError err)
            return err;

        var nums = new List<double>();
        foreach (var item in FormulaCoercion.FlattenValues(val))
        {
            if (FormulaCoercion.TryCoerceDouble(item, out double d))
            {
                nums.Add(d);
            }
        }

        if (k < 1 || k > nums.Count)
            return OdfFormulaError.Num;
        nums.Sort((x, y) => y.CompareTo(x));
        return ToNumericResult(nums[k - 1]);
    }

    internal static object EvaluateSmall(List<AstNode> arguments, IEvaluationContext context)
    {
        if (arguments.Count != 2)
            return OdfFormulaError.Value;
        var kVal = arguments[1].Evaluate(context);
        if (!FormulaCoercion.TryCoerceDouble(kVal, out double kD))
            return OdfFormulaError.Value;
        int k = (int)kD;

        var val = arguments[0].Evaluate(context);
        if (val is OdfFormulaError err)
            return err;

        var nums = new List<double>();
        foreach (var item in FormulaCoercion.FlattenValues(val))
        {
            if (FormulaCoercion.TryCoerceDouble(item, out double d))
            {
                nums.Add(d);
            }
        }

        if (k < 1 || k > nums.Count)
            return OdfFormulaError.Num;
        nums.Sort();
        return ToNumericResult(nums[k - 1]);
    }

    internal static object EvaluateRank(List<AstNode> arguments, IEvaluationContext context)
    {
        if (arguments.Count < 2 || arguments.Count > 3)
            return OdfFormulaError.Value;
        var numVal = arguments[0].Evaluate(context);
        if (!FormulaCoercion.TryCoerceDouble(numVal, out double number))
            return OdfFormulaError.Value;

        var refVal = arguments[1].Evaluate(context);
        if (refVal is OdfFormulaError err)
            return err;

        bool ascending = false;
        if (arguments.Count == 3)
        {
            var orderVal = arguments[2].Evaluate(context);
            if (!FormulaCoercion.TryCoerceDouble(orderVal, out double oD))
                return OdfFormulaError.Value;
            ascending = oD != 0;
        }

        var nums = new List<double>();
        foreach (var item in FormulaCoercion.FlattenValues(refVal))
        {
            if (FormulaCoercion.TryCoerceDouble(item, out double d))
            {
                nums.Add(d);
            }
        }

        if (!nums.Contains(number))
            return OdfFormulaError.NA;

        if (ascending)
        {
            nums.Sort();
            return (double)(nums.IndexOf(number) + 1);
        }
        else
        {
            nums.Sort((x, y) => y.CompareTo(x));
            return (double)(nums.IndexOf(number) + 1);
        }
    }

    internal static object EvaluatePercentile(List<AstNode> arguments, IEvaluationContext context)
    {
        if (arguments.Count != 2)
            return OdfFormulaError.Value;
        var pVal = arguments[1].Evaluate(context);
        if (!FormulaCoercion.TryCoerceDouble(pVal, out double p) || p < 0 || p > 1)
            return OdfFormulaError.Num;

        var val = arguments[0].Evaluate(context);
        if (val is OdfFormulaError err)
            return err;

        var nums = new List<double>();
        foreach (var item in FormulaCoercion.FlattenValues(val))
        {
            if (FormulaCoercion.TryCoerceDouble(item, out double d))
                nums.Add(d);
        }
        if (nums.Count == 0)
            return OdfFormulaError.Num;

        nums.Sort();
        double idx = p * (nums.Count - 1);
        int i = (int)Math.Floor(idx);
        double f = idx - i;
        if (i >= nums.Count - 1)
            return ToNumericResult(nums[nums.Count - 1]);
        return ToNumericResult(nums[i] + f * (nums[i + 1] - nums[i]));
    }

    internal static object EvaluateQuartile(List<AstNode> arguments, IEvaluationContext context)
    {
        if (arguments.Count != 2)
            return OdfFormulaError.Value;
        var qVal = arguments[1].Evaluate(context);
        if (!FormulaCoercion.TryCoerceDouble(qVal, out double qD))
            return OdfFormulaError.Value;
        int q = (int)qD;
        if (q < 0 || q > 4)
            return OdfFormulaError.Num;

        var val = arguments[0].Evaluate(context);
        if (val is OdfFormulaError err)
            return err;

        var nums = new List<double>();
        foreach (var item in FormulaCoercion.FlattenValues(val))
        {
            if (FormulaCoercion.TryCoerceDouble(item, out double d))
                nums.Add(d);
        }
        if (nums.Count == 0)
            return OdfFormulaError.Num;

        nums.Sort();
        double p = q switch
        {
            0 => 0.0,
            1 => 0.25,
            2 => 0.5,
            3 => 0.75,
            4 => 1.0,
            _ => 0.0
        };

        double idx = p * (nums.Count - 1);
        int i = (int)Math.Floor(idx);
        double f = idx - i;
        if (i >= nums.Count - 1)
            return ToNumericResult(nums[nums.Count - 1]);
        return ToNumericResult(nums[i] + f * (nums[i + 1] - nums[i]));
    }



    internal static object EvaluateCountA(List<AstNode> arguments, IEvaluationContext context)
    {
        int count = 0;
        foreach (var arg in arguments)
        {
            var val = arg.Evaluate(context);
            foreach (var innerVal in FormulaCoercion.FlattenValues(val))
            {
                if (innerVal != null && (!(innerVal is string s) || s.Length > 0))
                {
                    count++;
                }
            }
        }
        return (double)count;
    }

    internal static object EvaluateCountBlank(List<AstNode> arguments, IEvaluationContext context)
    {
        if (arguments.Count != 1)
            return OdfFormulaError.Value;

        if (context is IOdfBlankCheckableContext blankCheckable)
        {
            if (arguments[0] is RangeReferenceNode rangeNode)
            {
                object[,] values = context.GetRangeValues(rangeNode.Range);
                int minRow = Math.Min(rangeNode.Range.StartAddress.Row, rangeNode.Range.EndAddress.Row);
                int minCol = Math.Min(rangeNode.Range.StartAddress.Column, rangeNode.Range.EndAddress.Column);
                string? sheetName = rangeNode.Range.StartAddress.SheetName;
                int blankCount = 0;

                for (int r = 0; r < values.GetLength(0); r++)
                {
                    for (int c = 0; c < values.GetLength(1); c++)
                    {
                        var cellAddress = new OdfCellAddress(minRow + r, minCol + c, sheetName);
                        if (blankCheckable.IsBlank(cellAddress) ||
                            values[r, c] is null ||
                            (values[r, c] is string cellText && cellText.Length == 0))
                        {
                            blankCount++;
                        }
                    }
                }

                return (double)blankCount;
            }

            if (arguments[0] is CellAddressNode cellNode)
            {
                if (blankCheckable.IsBlank(cellNode.Address))
                {
                    return 1.0;
                }

                object singleVal = cellNode.Evaluate(context);
                return singleVal is null || (singleVal is string singleText && singleText.Length == 0)
                    ? 1.0
                    : 0.0;
            }
        }

        var val = arguments[0].Evaluate(context);
        int count = 0;
        foreach (var innerVal in FormulaCoercion.FlattenValues(val))
        {
            if (innerVal == null || (innerVal is string s && s.Length == 0))
            {
                count++;
            }
        }
        return (double)count;
    }

    internal static object EvaluateAverageIf(List<AstNode> arguments, IEvaluationContext context)
    {
        if (arguments.Count < 2 || arguments.Count > 3)
            return OdfFormulaError.Value;

        if (arguments[0] is not RangeReferenceNode rangeNode)
            return OdfFormulaError.Value;
        var range = rangeNode.Range;

        var criteriaVal = arguments[1].Evaluate(context);
        if (criteriaVal is OdfFormulaError err)
            return err;

        OdfCellRange avgRange = range;
        if (arguments.Count == 3)
        {
            if (arguments[2] is not RangeReferenceNode avgRangeNode)
                return OdfFormulaError.Value;
            avgRange = avgRangeNode.Range;
        }

        object[,] rangeValues = context.GetRangeValues(range);
        object[,] avgValues = context.GetRangeValues(avgRange);

        int rows = rangeValues.GetLength(0);
        int cols = rangeValues.GetLength(1);

        double sum = 0;
        int count = 0;
        var criteria = new CriteriaMatcher(criteriaVal);

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                object cellVal = rangeValues[r, c];
                if (criteria.Matches(cellVal))
                {
                    if (r < avgValues.GetLength(0) && c < avgValues.GetLength(1))
                    {
                        object avgVal = avgValues[r, c];
                        if (FormulaCoercion.TryCoerceDouble(avgVal, out double num))
                        {
                            sum += num;
                            count++;
                        }
                    }
                }
            }
        }

        return count == 0 ? OdfFormulaError.Div0 : ToNumericResult(sum / count);
    }

    internal static object EvaluateSumIfs(List<AstNode> arguments, IEvaluationContext context)
    {
        if (arguments.Count < 3 || arguments.Count % 2 == 0)
            return OdfFormulaError.Value;

        if (arguments[0] is not RangeReferenceNode sumRangeNode)
            return OdfFormulaError.Value;
        var sumRange = sumRangeNode.Range;
        object[,] sumValues = context.GetRangeValues(sumRange);
        int rows = sumValues.GetLength(0);
        int cols = sumValues.GetLength(1);

        int pairsCount = (arguments.Count - 1) / 2;
        var criteriaRanges = new object[pairsCount][,];
        var matchers = new CriteriaMatcher[pairsCount];

        for (int i = 0; i < pairsCount; i++)
        {
            if (arguments[1 + i * 2] is not RangeReferenceNode rNode)
                return OdfFormulaError.Value;
            criteriaRanges[i] = context.GetRangeValues(rNode.Range);
            if (criteriaRanges[i].GetLength(0) != rows || criteriaRanges[i].GetLength(1) != cols)
                return OdfFormulaError.Value;

            var cVal = arguments[2 + i * 2].Evaluate(context);
            if (cVal is OdfFormulaError err)
                return err;
            matchers[i] = new CriteriaMatcher(cVal);
        }

        double sum = 0;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                bool allMatch = true;
                for (int i = 0; i < pairsCount; i++)
                {
                    if (!matchers[i].Matches(criteriaRanges[i][r, c]))
                    {
                        allMatch = false;
                        break;
                    }
                }
                if (allMatch)
                {
                    if (FormulaCoercion.TryCoerceDouble(sumValues[r, c], out double num))
                    {
                        sum += num;
                    }
                }
            }
        }

        return ToNumericResult(sum);
    }

    internal static object EvaluateAverageIfs(List<AstNode> arguments, IEvaluationContext context)
    {
        if (arguments.Count < 3 || arguments.Count % 2 == 0)
            return OdfFormulaError.Value;

        if (arguments[0] is not RangeReferenceNode avgRangeNode)
            return OdfFormulaError.Value;
        var avgRange = avgRangeNode.Range;
        object[,] avgValues = context.GetRangeValues(avgRange);
        int rows = avgValues.GetLength(0);
        int cols = avgValues.GetLength(1);

        int pairsCount = (arguments.Count - 1) / 2;
        var criteriaRanges = new object[pairsCount][,];
        var matchers = new CriteriaMatcher[pairsCount];

        for (int i = 0; i < pairsCount; i++)
        {
            if (arguments[1 + i * 2] is not RangeReferenceNode rNode)
                return OdfFormulaError.Value;
            criteriaRanges[i] = context.GetRangeValues(rNode.Range);
            if (criteriaRanges[i].GetLength(0) != rows || criteriaRanges[i].GetLength(1) != cols)
                return OdfFormulaError.Value;

            var cVal = arguments[2 + i * 2].Evaluate(context);
            if (cVal is OdfFormulaError err)
                return err;
            matchers[i] = new CriteriaMatcher(cVal);
        }

        double sum = 0;
        int count = 0;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                bool allMatch = true;
                for (int i = 0; i < pairsCount; i++)
                {
                    if (!matchers[i].Matches(criteriaRanges[i][r, c]))
                    {
                        allMatch = false;
                        break;
                    }
                }
                if (allMatch)
                {
                    if (FormulaCoercion.TryCoerceDouble(avgValues[r, c], out double num))
                    {
                        sum += num;
                        count++;
                    }
                }
            }
        }

        return count == 0 ? OdfFormulaError.Div0 : ToNumericResult(sum / count);
    }

    internal static object EvaluateCountIfs(List<AstNode> arguments, IEvaluationContext context)
    {
        if (arguments.Count < 2 || arguments.Count % 2 != 0)
            return OdfFormulaError.Value;

        int pairsCount = arguments.Count / 2;
        var criteriaRanges = new object[pairsCount][,];
        var matchers = new CriteriaMatcher[pairsCount];

        int rows = -1;
        int cols = -1;

        for (int i = 0; i < pairsCount; i++)
        {
            if (arguments[i * 2] is not RangeReferenceNode rNode)
                return OdfFormulaError.Value;
            var rangeVal = context.GetRangeValues(rNode.Range);
            criteriaRanges[i] = rangeVal;
            if (i == 0)
            {
                rows = rangeVal.GetLength(0);
                cols = rangeVal.GetLength(1);
            }
            else
            {
                if (rangeVal.GetLength(0) != rows || rangeVal.GetLength(1) != cols)
                    return OdfFormulaError.Value;
            }

            var cVal = arguments[1 + i * 2].Evaluate(context);
            if (cVal is OdfFormulaError err)
                return err;
            matchers[i] = new CriteriaMatcher(cVal);
        }

        int count = 0;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                bool allMatch = true;
                for (int i = 0; i < pairsCount; i++)
                {
                    if (!matchers[i].Matches(criteriaRanges[i][r, c]))
                    {
                        allMatch = false;
                        break;
                    }
                }
                if (allMatch)
                {
                    count++;
                }
            }
        }

        return (double)count;
    }
}

