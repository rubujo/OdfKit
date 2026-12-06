using System.Globalization;
using System;
using OdfKit.Formula;
using OdfKit.Spreadsheet;

namespace OdfKit.Formula.AST;

/// <summary>
/// Represents an AST node for a unary operator.
/// 代表單元運算子 (Unary Operator) 的 AST 節點。
/// </summary>
/// <param name="op">The unary operator character. / 單元運算子字元。</param>
/// <param name="child">The child AST node. / 子 AST 節點。</param>
public class UnaryNode(char op, AstNode child) : AstNode
{
    /// <summary>
    /// Gets ranges.
    /// 取得 Ranges。
    /// </summary>
    /// <inheritdoc />
    public override List<OdfCellRange> GetRanges(IEvaluationContext context)
    {
        EnsureStack();
        return child.GetRanges(context);
    }

    /// <summary>
    /// Performs evaluate.
    /// 執行 Evaluate。
    /// </summary>
    /// <inheritdoc />
    public override object Evaluate(IEvaluationContext context)
    {
        EnsureStack();
        var val = child.Evaluate(context);
        val = FormulaCoercion.ToScalar(child, val, context);
        if (val is OdfFormulaError err)
            return err;

        if (val is object[,] array)
        {
            var result = new object[array.GetLength(0), array.GetLength(1)];
            for (int row = 0; row < array.GetLength(0); row++)
            {
                for (int column = 0; column < array.GetLength(1); column++)
                    result[row, column] = EvaluateScalar(array[row, column]);
            }
            return result;
        }

        return EvaluateScalar(val);
    }

    private object EvaluateScalar(object val)
    {
        if (val is OdfFormulaError)
            return val;

        if (op == '%')
        {
            if (val is double d)
                return d / 100.0;
            if (val is string s && double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out double parsed))
                return parsed / 100.0;
            return OdfFormulaError.Value;
        }

        if (op == '+')
            return val;

        if (FormulaCoercion.TryCoerceDouble(val, out double number))
            return IsFinite(-number) ? -number : OdfFormulaError.Num;

        return OdfFormulaError.Value;
    }

    private static bool IsFinite(double value) =>
        !double.IsNaN(value) && !double.IsInfinity(value);

    /// <summary>
    /// Performs serialize.
    /// 執行 Serialize。
    /// </summary>
    /// <inheritdoc />
    public override string Serialize()
    {
        EnsureStack();
        if (op == '%')
            return $"{child.Serialize()}%";
        return $"{op}{child.Serialize()}";
    }
}

/// <summary>
/// Represents an AST node for a binary operator.
/// 代表二元運算子 (Binary Operator) 的 AST 節點。
/// </summary>
/// <param name="op">The binary operator string. / 二元運算子字串。</param>
/// <param name="left">The left AST node. / 左側 AST 節點。</param>
/// <param name="right">The right AST node. / 右側 AST 節點。</param>
public class BinaryNode(string op, AstNode left, AstNode right) : AstNode
{
    /// <summary>
    /// Gets ranges.
    /// 取得 Ranges。
    /// </summary>
    /// <inheritdoc />
    public override List<OdfCellRange> GetRanges(IEvaluationContext context)
    {
        EnsureStack();
        var list = new List<OdfCellRange>();
        list.AddRange(left.GetRanges(context));
        list.AddRange(right.GetRanges(context));
        return list;
    }

    /// <summary>
    /// Performs evaluate.
    /// 執行 Evaluate。
    /// </summary>
    /// <inheritdoc />
    public override object Evaluate(IEvaluationContext context)
    {
        EnsureStack();
        var leftVal = left.Evaluate(context);
        leftVal = FormulaCoercion.ToScalar(left, leftVal, context);
        if (leftVal is OdfFormulaError)
            return leftVal;

        var rightVal = right.Evaluate(context);
        rightVal = FormulaCoercion.ToScalar(right, rightVal, context);
        if (rightVal is OdfFormulaError)
            return rightVal;

        if (leftVal is object[,] || rightVal is object[,])
            return EvaluateArrays(leftVal, rightVal);

        bool leftIsBlank = IsBlankCellReference(left, context);
        bool rightIsBlank = IsBlankCellReference(right, context);
        if (op == "&")
        {
            if (leftIsBlank)
            {
                leftVal = string.Empty;
            }

            if (rightIsBlank)
            {
                rightVal = string.Empty;
            }
        }
        else if (!IsMathOp(op))
        {
            if (leftIsBlank && !rightIsBlank)
            {
                leftVal = CoerceBlankForComparison(rightVal);
            }
            else if (rightIsBlank && !leftIsBlank)
            {
                rightVal = CoerceBlankForComparison(leftVal);
            }
        }

        return EvaluateScalar(leftVal, rightVal);
    }

    private static bool IsBlankCellReference(AstNode node, IEvaluationContext context) =>
        node is CellAddressNode cellNode &&
        context is IOdfBlankCheckableContext blankCheckable &&
        blankCheckable.IsBlank(cellNode.Address);

    private static object CoerceBlankForComparison(object other) => other switch
    {
        string => string.Empty,
        bool => false,
        _ => 0.0
    };

    private object EvaluateArrays(object leftValue, object rightValue)
    {
        object[,]? leftArray = leftValue as object[,];
        object[,]? rightArray = rightValue as object[,];
        int rows = Math.Max(leftArray?.GetLength(0) ?? 1, rightArray?.GetLength(0) ?? 1);
        int columns = Math.Max(leftArray?.GetLength(1) ?? 1, rightArray?.GetLength(1) ?? 1);
        if (!HasCompatibleShape(leftArray, rows, columns) ||
            !HasCompatibleShape(rightArray, rows, columns))
        {
            return OdfFormulaError.NA;
        }

        var result = new object[rows, columns];
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                object leftItem = GetArrayItem(leftArray, leftValue, row, column);
                object rightItem = GetArrayItem(rightArray, rightValue, row, column);
                result[row, column] = EvaluateScalar(leftItem, rightItem);
            }
        }
        return result;
    }

    private static bool HasCompatibleShape(object[,]? array, int rows, int columns)
        => array is null ||
            (array.GetLength(0) is 1 || array.GetLength(0) == rows) &&
            (array.GetLength(1) is 1 || array.GetLength(1) == columns);

    private static object GetArrayItem(
        object[,]? array,
        object scalar,
        int row,
        int column)
    {
        if (array is null)
            return scalar;
        int sourceRow = array.GetLength(0) == 1 ? 0 : row;
        int sourceColumn = array.GetLength(1) == 1 ? 0 : column;
        return array[sourceRow, sourceColumn];
    }

    private object EvaluateScalar(object leftVal, object rightVal)
    {
        if (leftVal is OdfFormulaError)
            return leftVal;
        if (rightVal is OdfFormulaError)
            return rightVal;

        if (op == "&")
        {
            string leftText = FormatValue(leftVal);
            string rightText = FormatValue(rightVal);
            if ((long)leftText.Length + rightText.Length > FormulaCoercion.MaxStringResultLength)
                return OdfFormulaError.Value;

            return string.Concat(leftText, rightText);
        }

        // 數學運算子
        if (IsMathOp(op))
        {
            if (!TryCoerceDouble(leftVal, out double leftNum) || !TryCoerceDouble(rightVal, out double rightNum))
                return OdfFormulaError.Value;

            object result = op switch
            {
                "+" => leftNum + rightNum,
                "-" => leftNum - rightNum,
                "*" => leftNum * rightNum,
                "/" => rightNum == 0 ? OdfFormulaError.Div0 : leftNum / rightNum,
                "^" => leftNum == 0 && rightNum == 0
                    ? OdfFormulaError.Num
                    : Math.Pow(leftNum, rightNum),
                _ => OdfFormulaError.Value
            };
            return result is double number &&
                (double.IsNaN(number) || double.IsInfinity(number))
                ? OdfFormulaError.Num
                : result;
        }

        // 比較運算子
        return EvaluateComparison(leftVal, op, rightVal);
    }

    private static bool IsMathOp(string op) => op == "+" || op == "-" || op == "*" || op == "/" || op == "^";

    private static string FormatValue(object val)
    {
        if (val is bool b)
            return b ? "TRUE" : "FALSE";
        return val.ToString() ?? "";
    }

    private static bool TryCoerceDouble(object val, out double result)
    {
        if (val is double d)
        { result = d; return true; }
        if (val is bool b)
        { result = b ? 1.0 : 0.0; return true; }
        if (val is string s)
            return double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out result);
        result = 0;
        return false;
    }

    private static object EvaluateComparison(object left, string op, object right)
    {
        if (left.GetType() != right.GetType())
        {
            if (op == "=")
                return false;
            if (op == "<>")
                return true;

            return EvaluateOrderedComparison(FormulaCoercion.CompareValues(left, right), op);
        }

        int comp;
        if (left is double d1 && right is double d2)
        {
            comp = d1.CompareTo(d2);
        }
        else if (left is bool b1 && right is bool b2)
        {
            comp = b1.CompareTo(b2);
        }
        else
        {
            // 字串比較（不區分大小寫）
            comp = string.Compare(left.ToString(), right.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        return EvaluateOrderedComparison(comp, op);
    }

    private static object EvaluateOrderedComparison(int comparison, string op)
    {
        return op switch
        {
            "=" => comparison == 0,
            "<" => comparison < 0,
            ">" => comparison > 0,
            "<=" => comparison <= 0,
            ">=" => comparison >= 0,
            "<>" => comparison != 0,
            _ => OdfFormulaError.Value
        };
    }

    /// <summary>
    /// Performs serialize.
    /// 執行 Serialize。
    /// </summary>
    /// <inheritdoc />
    public override string Serialize()
    {
        EnsureStack();
        return $"{left.Serialize()}{op}{right.Serialize()}";
    }
}
