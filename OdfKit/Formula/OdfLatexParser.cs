using System.Security;
using System.Text;
using OdfKit.Compliance;

namespace OdfKit.Formula;

/// <summary>
/// Clean-room bounded TeX/LaTeX math-mode parser targeting W3C MathML 3.0 Presentation Markup.
/// 依據 W3C MathML 3.0 Presentation Markup 與標準 TeX/LaTeX 數學模式語法的有界淨室剖析器。
/// </summary>
internal static class OdfLatexParser
{
    private const string MathMlNamespace = "http://www.w3.org/1998/Math/MathML";
    internal const int MaxInputLength = 65_536;
    internal const int MaxNestingDepth = 64;
    internal const int MaxNodeCount = 16_384;

    private static readonly Dictionary<string, string> GreekLetters = new(StringComparer.Ordinal)
    {
        ["alpha"] = "α",
        ["beta"] = "β",
        ["gamma"] = "γ",
        ["delta"] = "δ",
        ["epsilon"] = "ϵ",
        ["varepsilon"] = "ε",
        ["zeta"] = "ζ",
        ["eta"] = "η",
        ["theta"] = "θ",
        ["vartheta"] = "ϑ",
        ["iota"] = "ι",
        ["kappa"] = "κ",
        ["lambda"] = "λ",
        ["mu"] = "μ",
        ["nu"] = "ν",
        ["xi"] = "ξ",
        ["omicron"] = "ο",
        ["pi"] = "π",
        ["varpi"] = "ϖ",
        ["rho"] = "ρ",
        ["varrho"] = "ϱ",
        ["sigma"] = "σ",
        ["varsigma"] = "ς",
        ["tau"] = "τ",
        ["upsilon"] = "υ",
        ["phi"] = "ϕ",
        ["varphi"] = "φ",
        ["chi"] = "χ",
        ["psi"] = "ψ",
        ["omega"] = "ω",
        ["Alpha"] = "Α",
        ["Beta"] = "Β",
        ["Gamma"] = "Γ",
        ["Delta"] = "Δ",
        ["Epsilon"] = "Ε",
        ["Zeta"] = "Ζ",
        ["Eta"] = "Η",
        ["Theta"] = "Θ",
        ["Iota"] = "Ι",
        ["Kappa"] = "Κ",
        ["Lambda"] = "Λ",
        ["Mu"] = "Μ",
        ["Nu"] = "Ν",
        ["Xi"] = "Ξ",
        ["Omicron"] = "Ο",
        ["Pi"] = "Π",
        ["Rho"] = "Ρ",
        ["Sigma"] = "Σ",
        ["Tau"] = "Τ",
        ["Upsilon"] = "Υ",
        ["Phi"] = "Φ",
        ["Chi"] = "Χ",
        ["Psi"] = "Ψ",
        ["Omega"] = "Ω",
    };

    private static readonly Dictionary<string, string> IdentifierSymbols = new(StringComparer.Ordinal)
    {
        ["infty"] = "∞",
        ["partial"] = "∂",
        ["nabla"] = "∇",
        ["hbar"] = "ℏ",
        ["ell"] = "ℓ",
        ["Re"] = "ℜ",
        ["Im"] = "ℑ",
        ["aleph"] = "ℵ",
        ["emptyset"] = "∅",
        ["varnothing"] = "∅",
        ["imath"] = "ı",
        ["jmath"] = "ȷ",
        ["wp"] = "℘",
    };

    private static readonly Dictionary<string, (string Symbol, bool IsLimitOperator, bool IsIntegral)> LargeOperators = new(StringComparer.Ordinal)
    {
        ["sum"] = ("∑", true, false),
        ["prod"] = ("∏", true, false),
        ["coprod"] = ("∐", true, false),
        ["int"] = ("∫", false, true),
        ["iint"] = ("∬", false, true),
        ["iiint"] = ("∭", false, true),
        ["oint"] = ("∮", false, true),
        ["bigcup"] = ("⋃", true, false),
        ["bigcap"] = ("⋂", true, false),
        ["bigoplus"] = ("⨁", true, false),
        ["bigotimes"] = ("⨂", true, false),
        ["bigsqcup"] = ("⨆", true, false),
        ["bigvee"] = ("⋁", true, false),
        ["bigwedge"] = ("⋀", true, false),
        ["biguplus"] = ("⨄", true, false),
    };

    private static readonly Dictionary<string, (string Name, bool TakesLimits)> NamedOperators = new(StringComparer.Ordinal)
    {
        ["lim"] = ("lim", true),
        ["limsup"] = ("lim sup", true),
        ["liminf"] = ("lim inf", true),
        ["max"] = ("max", true),
        ["min"] = ("min", true),
        ["sup"] = ("sup", true),
        ["inf"] = ("inf", true),
        ["det"] = ("det", true),
        ["gcd"] = ("gcd", true),
        ["Pr"] = ("Pr", true),
        ["sin"] = ("sin", false),
        ["cos"] = ("cos", false),
        ["tan"] = ("tan", false),
        ["cot"] = ("cot", false),
        ["sec"] = ("sec", false),
        ["csc"] = ("csc", false),
        ["arcsin"] = ("arcsin", false),
        ["arccos"] = ("arccos", false),
        ["arctan"] = ("arctan", false),
        ["sinh"] = ("sinh", false),
        ["cosh"] = ("cosh", false),
        ["tanh"] = ("tanh", false),
        ["coth"] = ("coth", false),
        ["log"] = ("log", false),
        ["ln"] = ("ln", false),
        ["lg"] = ("lg", false),
        ["exp"] = ("exp", false),
        ["arg"] = ("arg", false),
        ["deg"] = ("deg", false),
        ["dim"] = ("dim", false),
        ["hom"] = ("hom", false),
        ["ker"] = ("ker", false),
        ["mod"] = ("mod", false),
        ["bmod"] = ("mod", false),
    };

    private static readonly Dictionary<string, string> OperatorSymbols = new(StringComparer.Ordinal)
    {
        ["pm"] = "±",
        ["mp"] = "∓",
        ["times"] = "×",
        ["div"] = "÷",
        ["cdot"] = "⋅",
        ["ast"] = "∗",
        ["star"] = "⋆",
        ["circ"] = "∘",
        ["bullet"] = "•",
        ["oplus"] = "⊕",
        ["ominus"] = "⊖",
        ["otimes"] = "⊗",
        ["oslash"] = "⊘",
        ["odot"] = "⊙",
        ["leq"] = "≤",
        ["le"] = "≤",
        ["geq"] = "≥",
        ["ge"] = "≥",
        ["neq"] = "≠",
        ["ne"] = "≠",
        ["approx"] = "≈",
        ["equiv"] = "≡",
        ["sim"] = "∼",
        ["simeq"] = "≃",
        ["cong"] = "≅",
        ["propto"] = "∝",
        ["ll"] = "≪",
        ["gg"] = "≫",
        ["in"] = "∈",
        ["notin"] = "∉",
        ["ni"] = "∋",
        ["subset"] = "⊂",
        ["supset"] = "⊃",
        ["subseteq"] = "⊆",
        ["supseteq"] = "⊇",
        ["cup"] = "∪",
        ["cap"] = "∩",
        ["setminus"] = "∖",
        ["forall"] = "∀",
        ["exists"] = "∃",
        ["nexists"] = "∄",
        ["neg"] = "¬",
        ["lnot"] = "¬",
        ["land"] = "∧",
        ["wedge"] = "∧",
        ["lor"] = "∨",
        ["vee"] = "∨",
        ["to"] = "→",
        ["rightarrow"] = "→",
        ["leftarrow"] = "←",
        ["gets"] = "←",
        ["leftrightarrow"] = "↔",
        ["Rightarrow"] = "⇒",
        ["Leftarrow"] = "⇐",
        ["Leftrightarrow"] = "⇔",
        ["iff"] = "⇔",
        ["mapsto"] = "↦",
        ["uparrow"] = "↑",
        ["downarrow"] = "↓",
        ["Uparrow"] = "⇑",
        ["Downarrow"] = "⇓",
        ["angle"] = "∠",
        ["perp"] = "⊥",
        ["parallel"] = "∥",
        ["therefore"] = "∴",
        ["because"] = "∵",
        ["dots"] = "…",
        ["ldots"] = "…",
        ["cdots"] = "⋯",
        ["vdots"] = "⋮",
        ["ddots"] = "⋱",
        ["degree"] = "°",
        ["mid"] = "∣",
        ["nmid"] = "∤",
        ["langle"] = "⟨",
        ["rangle"] = "⟩",
        ["lfloor"] = "⌊",
        ["rfloor"] = "⌋",
        ["lceil"] = "⌈",
        ["rceil"] = "⌉",
        ["backslash"] = "\\",
        ["lbrace"] = "{",
        ["rbrace"] = "}",
        ["lvert"] = "|",
        ["rvert"] = "|",
        ["lVert"] = "‖",
        ["rVert"] = "‖",
        ["{"] = "{",
        ["}"] = "}",
        ["|"] = "‖",
        ["%"] = "%",
        ["$"] = "$",
        ["#"] = "#",
        ["&"] = "&",
        ["_"] = "_",
    };

    private static readonly Dictionary<string, string> SpaceWidths = new(StringComparer.Ordinal)
    {
        [","] = "0.167em",
        ["thinspace"] = "0.167em",
        [":"] = "0.222em",
        ["medspace"] = "0.222em",
        [";"] = "0.278em",
        ["thickspace"] = "0.278em",
        ["!"] = "-0.167em",
        [" "] = "0.25em",
        ["enspace"] = "0.5em",
        ["quad"] = "1em",
        ["qquad"] = "2em",
    };

    private static readonly Dictionary<string, string> MathVariants = new(StringComparer.Ordinal)
    {
        ["mathbf"] = "bold",
        ["mathit"] = "italic",
        ["mathrm"] = "normal",
        ["mathsf"] = "sans-serif",
        ["mathtt"] = "monospace",
        ["mathcal"] = "script",
        ["mathbb"] = "double-struck",
        ["mathfrak"] = "fraktur",
        ["boldsymbol"] = "bold-italic",
    };

    private static readonly Dictionary<string, (string Symbol, bool IsOver)> Accents = new(StringComparer.Ordinal)
    {
        ["hat"] = ("^", true),
        ["widehat"] = ("^", true),
        ["bar"] = ("¯", true),
        ["overline"] = ("¯", true),
        ["vec"] = ("→", true),
        ["tilde"] = ("~", true),
        ["widetilde"] = ("~", true),
        ["dot"] = ("˙", true),
        ["ddot"] = ("¨", true),
        ["underline"] = ("_", false),
    };

    private static readonly Dictionary<string, (string? Left, string? Right)> Environments = new(StringComparer.Ordinal)
    {
        ["matrix"] = (null, null),
        ["smallmatrix"] = (null, null),
        ["aligned"] = (null, null),
        ["array"] = (null, null),
        ["pmatrix"] = ("(", ")"),
        ["bmatrix"] = ("[", "]"),
        ["Bmatrix"] = ("{", "}"),
        ["vmatrix"] = ("|", "|"),
        ["Vmatrix"] = ("‖", "‖"),
        ["cases"] = ("{", null),
    };

    /// <summary>
    /// Parses a LaTeX math-mode string and serializes it as a MathML <c>math</c> element.
    /// 解析 LaTeX 數學模式字串並序列化為 MathML <c>math</c> 元素。
    /// </summary>
    internal static string ConvertToMathMl(string latex)
    {
        if (latex.Length > MaxInputLength)
        {
            throw new ArgumentException(
                OdfLocalizer.GetMessage("Err_OdfFormulaLatexConverter_LatexParsingFailed",
                    $"Input length exceeds maximum of {MaxInputLength} characters."),
                nameof(latex));
        }

        List<MathNode> nodes;
        try
        {
            var parser = new ParserState(latex);
            nodes = parser.ParseRoot();
        }
        catch (FormatException ex)
        {
            throw new ArgumentException(
                OdfLocalizer.GetMessage("Err_OdfFormulaLatexConverter_LatexParsingFailed", ex.Message),
                nameof(latex),
                ex);
        }

        var sb = new StringBuilder();
        sb.Append($"<math xmlns=\"{MathMlNamespace}\">");
        if (nodes.Count > 0)
        {
            sb.Append("<mrow>");
            foreach (MathNode node in nodes)
            {
                node.WriteTo(sb);
            }
            sb.Append("</mrow>");
        }
        sb.Append("</math>");
        return sb.ToString();
    }

    private static FormatException CreateParseError(string detail)
        => new(detail);

    private sealed class ParserState(string input)
    {
        private readonly string _input = input;
        private int _pos;
        private int _depth;
        private int _nodeCount;

        public List<MathNode> ParseRoot()
        {
            List<MathNode> nodes = ParseSequence(stopCondition: StopCondition.EndOfInput, activeEnvironment: null);
            if (_pos < _input.Length)
            {
                throw CreateParseError($"Unexpected token at position {_pos}.");
            }
            return nodes;
        }

        private MathNode RegisterNode(MathNode node)
        {
            if (++_nodeCount > MaxNodeCount)
            {
                throw CreateParseError($"AST node count exceeds maximum of {MaxNodeCount}.");
            }
            return node;
        }

        private void EnterDepth()
        {
            if (++_depth > MaxNestingDepth)
            {
                throw CreateParseError($"Nesting depth exceeds maximum of {MaxNestingDepth}.");
            }
        }

        private void ExitDepth() => _depth--;

        private void SkipWhitespace()
        {
            while (_pos < _input.Length && char.IsWhiteSpace(_input[_pos]))
            {
                _pos++;
            }
        }

        private List<MathNode> ParseSequence(StopCondition stopCondition, string? activeEnvironment)
        {
            var items = new List<MathNode>();
            while (true)
            {
                SkipWhitespace();
                if (_pos >= _input.Length)
                {
                    if (stopCondition == StopCondition.EndOfInput)
                    {
                        break;
                    }
                    throw CreateParseError("Unexpected end of LaTeX input.");
                }

                char ch = _input[_pos];
                if (ch == '}')
                {
                    if (stopCondition == StopCondition.CloseBrace)
                    {
                        _pos++;
                        break;
                    }
                    throw CreateParseError($"Unexpected '}}' at position {_pos}.");
                }

                if (ch == '&')
                {
                    if (stopCondition == StopCondition.EnvironmentCell)
                    {
                        break;
                    }
                    throw CreateParseError($"Unexpected alignment tab '&' outside environment at position {_pos}.");
                }

                if (ch == '\\')
                {
                    if (stopCondition == StopCondition.EnvironmentCell &&
                        (_pos + 1 < _input.Length && _input[_pos + 1] == '\\' ||
                         PeekCommandName() == "end"))
                    {
                        break;
                    }

                    if (stopCondition == StopCondition.RightDelimiter && PeekCommandName() == "right")
                    {
                        break;
                    }
                }

                if (ch is '^' or '_')
                {
                    if (items.Count == 0)
                    {
                        throw CreateParseError($"Missing base before '{ch}' at position {_pos}.");
                    }
                    items[items.Count - 1] = AttachScripts(items[items.Count - 1]);
                    continue;
                }

                if (ch == '\'')
                {
                    if (items.Count == 0)
                    {
                        throw CreateParseError($"Missing base before prime at position {_pos}.");
                    }
                    items[items.Count - 1] = AttachScripts(items[items.Count - 1]);
                    continue;
                }

                MathNode atom = ParsePrimaryAtom();
                if (_pos < _input.Length && (_input[_pos] is '^' or '_' or '\'' ||
                    LookaheadWhitespaceThenScriptOrLimit()))
                {
                    atom = AttachScripts(atom);
                }
                items.Add(atom);
            }

            return items;
        }

        private bool LookaheadWhitespaceThenScriptOrLimit()
        {
            int saved = _pos;
            SkipWhitespace();
            bool result = _pos < _input.Length && _input[_pos] is '^' or '_' or '\'';
            if (!result && _pos < _input.Length && _input[_pos] == '\\')
            {
                string cmd = PeekCommandName();
                result = cmd is "limits" or "nolimits";
            }
            _pos = saved;
            return result;
        }

        private MathNode AttachScripts(MathNode baseAtom)
        {
            MathNode? sub = null;
            MathNode? sup = null;
            bool? explicitLimits = null;
            var primeCount = 0;

            while (true)
            {
                SkipWhitespace();
                if (_pos >= _input.Length)
                {
                    break;
                }

                char ch = _input[_pos];
                if (ch == '\'')
                {
                    while (_pos < _input.Length && _input[_pos] == '\'')
                    {
                        primeCount++;
                        _pos++;
                    }
                    continue;
                }

                if (ch == '\\')
                {
                    string cmd = PeekCommandName();
                    if (cmd == "limits")
                    {
                        ConsumeCommand();
                        explicitLimits = true;
                        continue;
                    }
                    if (cmd == "nolimits")
                    {
                        ConsumeCommand();
                        explicitLimits = false;
                        continue;
                    }
                    break;
                }

                if (ch == '_')
                {
                    if (sub is not null)
                    {
                        throw CreateParseError($"Duplicate subscript at position {_pos}.");
                    }
                    _pos++;
                    sub = ParseScriptOperand();
                    continue;
                }

                if (ch == '^')
                {
                    if (sup is not null)
                    {
                        throw CreateParseError($"Duplicate superscript at position {_pos}.");
                    }
                    _pos++;
                    sup = ParseScriptOperand();
                    continue;
                }

                break;
            }

            if (primeCount > 0)
            {
                string primes = primeCount switch
                {
                    1 => "′",
                    2 => "″",
                    3 => "‴",
                    _ => new string('′', primeCount),
                };
                MathNode primeNode = RegisterNode(new TokenNode("mo", primes));
                if (sup is null)
                {
                    sup = primeNode;
                }
                else
                {
                    sup = RegisterNode(new RowNode([primeNode, sup]));
                }
            }

            if (sub is null && sup is null)
            {
                return baseAtom;
            }

            bool useLimits = explicitLimits ?? baseAtom.DefaultUsesLimits;
            return RegisterNode(new ScriptedNode(baseAtom, sub, sup, useLimits));
        }

        private MathNode ParseScriptOperand()
        {
            SkipWhitespace();
            if (_pos >= _input.Length || _input[_pos] is '}' or '&')
            {
                throw CreateParseError($"Missing script operand at position {_pos}.");
            }
            return ParsePrimaryAtom();
        }

        private MathNode ParseRequiredGroupOrSingleAtom()
        {
            SkipWhitespace();
            if (_pos >= _input.Length || _input[_pos] is '}' or '&')
            {
                throw CreateParseError($"Missing required argument at position {_pos}.");
            }
            if (_input[_pos] == '{')
            {
                return ParseBracedGroup();
            }
            return ParsePrimaryAtom();
        }

        private MathNode ParseBracedGroup()
        {
            if (_pos >= _input.Length || _input[_pos] != '{')
            {
                throw CreateParseError($"Expected '{{' at position {_pos}.");
            }
            _pos++;
            EnterDepth();
            try
            {
                List<MathNode> children = ParseSequence(StopCondition.CloseBrace, activeEnvironment: null);
                return RegisterNode(new RowNode(children));
            }
            finally
            {
                ExitDepth();
            }
        }

        private MathNode ParsePrimaryAtom()
        {
            SkipWhitespace();
            if (_pos >= _input.Length)
            {
                throw CreateParseError("Unexpected end of LaTeX input.");
            }

            char ch = _input[_pos];
            if (ch == '{')
            {
                return ParseBracedGroup();
            }

            if (ch == '\\')
            {
                return ParseCommandAtom();
            }

            if (IsAsciiDigit(ch))
            {
                return ParseNumber();
            }

            if (ch == '.' && _pos + 1 < _input.Length && IsAsciiDigit(_input[_pos + 1]))
            {
                return ParseNumber();
            }

            if (char.IsLetter(ch))
            {
                _pos++;
                return RegisterNode(new TokenNode("mi", ch.ToString()));
            }

            _pos++;
            return RegisterNode(new TokenNode("mo", ch.ToString()));
        }

        private MathNode ParseNumber()
        {
            int start = _pos;
            while (_pos < _input.Length && IsAsciiDigit(_input[_pos]))
            {
                _pos++;
            }
            if (_pos < _input.Length && _input[_pos] == '.' &&
                _pos + 1 < _input.Length && IsAsciiDigit(_input[_pos + 1]))
            {
                _pos++;
                while (_pos < _input.Length && IsAsciiDigit(_input[_pos]))
                {
                    _pos++;
                }
            }
            return RegisterNode(new TokenNode("mn", _input.Substring(start, _pos - start)));
        }

        private string PeekCommandName()
        {
            if (_pos >= _input.Length || _input[_pos] != '\\')
            {
                return string.Empty;
            }
            int i = _pos + 1;
            if (i >= _input.Length)
            {
                return string.Empty;
            }
            if (!IsAsciiLetter(_input[i]))
            {
                return _input[i].ToString();
            }
            int start = i;
            while (i < _input.Length && IsAsciiLetter(_input[i]))
            {
                i++;
            }
            return _input.Substring(start, i - start);
        }

        private string ConsumeCommand()
        {
            if (_pos >= _input.Length || _input[_pos] != '\\')
            {
                throw CreateParseError($"Expected command at position {_pos}.");
            }
            _pos++;
            if (_pos >= _input.Length)
            {
                throw CreateParseError("Trailing backslash at end of input.");
            }
            if (!IsAsciiLetter(_input[_pos]))
            {
                return _input[_pos++].ToString();
            }
            int start = _pos;
            while (_pos < _input.Length && IsAsciiLetter(_input[_pos]))
            {
                _pos++;
            }
            return _input.Substring(start, _pos - start);
        }

        private static bool IsAsciiDigit(char ch) => ch is >= '0' and <= '9';

        private static bool IsAsciiLetter(char ch) => ch is >= 'a' and <= 'z' or >= 'A' and <= 'Z';

        private MathNode ParseCommandAtom()
        {
            string cmd = ConsumeCommand();

            if (cmd == "\\")
            {
                SkipOptionalBracketArg();
                return RegisterNode(new RawMathMlNode("<mspace linebreak=\"newline\"/>"));
            }

            if (SpaceWidths.TryGetValue(cmd, out string? width))
            {
                return RegisterNode(new RawMathMlNode($"<mspace width=\"{width}\"/>"));
            }

            if (GreekLetters.TryGetValue(cmd, out string? greek))
            {
                return RegisterNode(new TokenNode("mi", greek));
            }

            if (IdentifierSymbols.TryGetValue(cmd, out string? ident))
            {
                return RegisterNode(new TokenNode("mi", ident));
            }

            if (LargeOperators.TryGetValue(cmd, out var largeOp))
            {
                return RegisterNode(new TokenNode("mo", largeOp.Symbol, defaultUsesLimits: largeOp.IsLimitOperator));
            }

            if (NamedOperators.TryGetValue(cmd, out var namedOp))
            {
                return RegisterNode(new TokenNode("mo", namedOp.Name, defaultUsesLimits: namedOp.TakesLimits));
            }

            if (OperatorSymbols.TryGetValue(cmd, out string? opSymbol))
            {
                return RegisterNode(new TokenNode("mo", opSymbol));
            }

            switch (cmd)
            {
                case "frac":
                case "dfrac":
                case "tfrac":
                case "cfrac":
                    {
                        EnterDepth();
                        try
                        {
                            MathNode num = EnsureRowNode(ParseRequiredGroupOrSingleAtom());
                            MathNode den = EnsureRowNode(ParseRequiredGroupOrSingleAtom());
                            return RegisterNode(new FractionNode(num, den, lineThicknessZero: false));
                        }
                        finally
                        {
                            ExitDepth();
                        }
                    }
                case "binom":
                case "dbinom":
                case "tbinom":
                    {
                        EnterDepth();
                        try
                        {
                            MathNode top = EnsureRowNode(ParseRequiredGroupOrSingleAtom());
                            MathNode bottom = EnsureRowNode(ParseRequiredGroupOrSingleAtom());
                            MathNode frac = RegisterNode(new FractionNode(top, bottom, lineThicknessZero: true));
                            return RegisterNode(new FencedNode("(", ")", [frac]));
                        }
                        finally
                        {
                            ExitDepth();
                        }
                    }
                case "sqrt":
                    {
                        EnterDepth();
                        try
                        {
                            SkipWhitespace();
                            MathNode? index = null;
                            if (_pos < _input.Length && _input[_pos] == '[')
                            {
                                index = ParseBracketedGroupAsRow();
                            }
                            MathNode radicand = ParseRequiredGroupOrSingleAtom();
                            return RegisterNode(new RadicalNode(radicand, index));
                        }
                        finally
                        {
                            ExitDepth();
                        }
                    }
                case "overset":
                case "underset":
                    {
                        EnterDepth();
                        try
                        {
                            MathNode script = EnsureRowNode(ParseRequiredGroupOrSingleAtom());
                            MathNode baseNode = EnsureRowNode(ParseRequiredGroupOrSingleAtom());
                            return RegisterNode(new OverUnderNode(baseNode, script, isOver: cmd == "overset"));
                        }
                        finally
                        {
                            ExitDepth();
                        }
                    }
                case "left":
                    return ParseLeftRight();
                case "right":
                    throw CreateParseError($"Unmatched '\\right' at position {_pos}.");
                case "begin":
                    return ParseEnvironment();
                case "end":
                    throw CreateParseError($"Unmatched '\\end' at position {_pos}.");
                case "text":
                case "textrm":
                case "mbox":
                    {
                        string text = ParseBracedRawText();
                        return RegisterNode(new TokenNode("mtext", text));
                    }
                case "operatorname":
                    {
                        string opName = ParseBracedRawText();
                        return RegisterNode(new TokenNode("mo", opName));
                    }
                case "pmod":
                    {
                        MathNode arg = ParseRequiredGroupOrSingleAtom();
                        return RegisterNode(new FencedNode("(", ")", [
                            RegisterNode(new TokenNode("mo", "mod")),
                        arg
                        ]));
                    }
                case "displaystyle":
                case "textstyle":
                case "scriptstyle":
                case "scriptscriptstyle":
                    {
                        bool? displayStyle = cmd switch
                        {
                            "displaystyle" => true,
                            "textstyle" => false,
                            _ => null,
                        };
                        SkipWhitespace();
                        if (_pos < _input.Length && _input[_pos] == '{')
                        {
                            MathNode inner = ParseBracedGroup();
                            return RegisterNode(new StyleNode(inner, displayStyle, mathVariant: null));
                        }
                        return RegisterNode(new RawMathMlNode(string.Empty));
                    }
                case "limits":
                case "nolimits":
                    throw CreateParseError($"'\\{cmd}' must follow an operator at position {_pos}.");
            }

            if (MathVariants.TryGetValue(cmd, out string? variant))
            {
                EnterDepth();
                try
                {
                    MathNode inner = ParseRequiredGroupOrSingleAtom();
                    return RegisterNode(new StyleNode(inner, displayStyle: null, mathVariant: variant));
                }
                finally
                {
                    ExitDepth();
                }
            }

            if (Accents.TryGetValue(cmd, out var accent))
            {
                EnterDepth();
                try
                {
                    MathNode inner = EnsureRowNode(ParseRequiredGroupOrSingleAtom());
                    MathNode mark = RegisterNode(new TokenNode("mo", accent.Symbol));
                    return RegisterNode(new OverUnderNode(inner, mark, accent.IsOver, isAccent: true));
                }
                finally
                {
                    ExitDepth();
                }
            }

            throw CreateParseError($"Unknown LaTeX command '\\{cmd}'.");
        }

        private MathNode ParseBracketedGroupAsRow()
        {
            _pos++; // skip '['
            int start = _pos;
            int depth = 0;
            while (_pos < _input.Length)
            {
                char c = _input[_pos];
                if (c == '{')
                {
                    depth++;
                }
                else if (c == '}' && depth > 0)
                {
                    depth--;
                }
                else if (c == ']' && depth == 0)
                {
                    string sub = _input.Substring(start, _pos - start);
                    _pos++;
                    var subParser = new ParserState(sub) { _depth = _depth, _nodeCount = _nodeCount };
                    List<MathNode> nodes = subParser.ParseRoot();
                    _nodeCount = subParser._nodeCount;
                    return RegisterNode(new RowNode(nodes));
                }
                _pos++;
            }
            throw CreateParseError("Unclosed '[' in optional argument.");
        }

        private void SkipOptionalBracketArg()
        {
            SkipWhitespace();
            if (_pos < _input.Length && _input[_pos] == '[')
            {
                _pos++;
                while (_pos < _input.Length && _input[_pos] != ']')
                {
                    _pos++;
                }
                if (_pos >= _input.Length)
                {
                    throw CreateParseError("Unclosed '[' in optional argument.");
                }
                _pos++;
            }
        }

        private string ParseBracedRawText()
        {
            SkipWhitespace();
            if (_pos >= _input.Length || _input[_pos] != '{')
            {
                throw CreateParseError($"Expected '{{' at position {_pos}.");
            }
            _pos++;
            var sb = new StringBuilder();
            int braceDepth = 1;
            while (_pos < _input.Length)
            {
                char ch = _input[_pos++];
                if (ch == '\\' && _pos < _input.Length)
                {
                    char escaped = _input[_pos++];
                    if (escaped is '{' or '}' or '%' or '$' or '&' or '_' or '#' or '\\')
                    {
                        sb.Append(escaped);
                    }
                    else
                    {
                        sb.Append('\\').Append(escaped);
                    }
                    continue;
                }
                if (ch == '{')
                {
                    braceDepth++;
                    sb.Append(ch);
                }
                else if (ch == '}')
                {
                    braceDepth--;
                    if (braceDepth == 0)
                    {
                        return sb.ToString();
                    }
                    sb.Append(ch);
                }
                else
                {
                    sb.Append(ch);
                }
            }
            throw CreateParseError("Unclosed '{' in text argument.");
        }

        private MathNode ParseLeftRight()
        {
            string? left = ParseDelimiterToken();
            EnterDepth();
            try
            {
                List<MathNode> inner = ParseSequence(StopCondition.RightDelimiter, activeEnvironment: null);
                if (PeekCommandName() != "right")
                {
                    throw CreateParseError("Expected '\\right' delimiter.");
                }
                ConsumeCommand();
                string? right = ParseDelimiterToken();
                return RegisterNode(new FencedNode(left, right, inner));
            }
            finally
            {
                ExitDepth();
            }
        }

        private string? ParseDelimiterToken()
        {
            SkipWhitespace();
            if (_pos >= _input.Length)
            {
                throw CreateParseError("Missing delimiter.");
            }

            char ch = _input[_pos];
            if (ch == '.')
            {
                _pos++;
                return null;
            }
            if (ch is '(' or ')' or '[' or ']' or '|' or '/')
            {
                _pos++;
                return ch.ToString();
            }
            if (ch == '\\')
            {
                string cmd = ConsumeCommand();
                return cmd switch
                {
                    "{" or "lbrace" => "{",
                    "}" or "rbrace" => "}",
                    "|" or "lVert" or "rVert" => "‖",
                    "lvert" or "rvert" => "|",
                    "langle" => "⟨",
                    "rangle" => "⟩",
                    "lfloor" => "⌊",
                    "rfloor" => "⌋",
                    "lceil" => "⌈",
                    "rceil" => "⌉",
                    "backslash" => "\\",
                    _ => throw CreateParseError($"Unsupported delimiter '\\{cmd}'."),
                };
            }

            throw CreateParseError($"Invalid delimiter '{ch}' at position {_pos}.");
        }

        private MathNode ParseEnvironment()
        {
            string envName = ParseBracedRawText().Trim();
            if (!Environments.TryGetValue(envName, out var delimiters))
            {
                throw CreateParseError($"Unsupported LaTeX environment '{envName}'.");
            }

            if (envName == "array")
            {
                // 消耗欄對齊規格（例如 {cc} 或 {l|r}）
                _ = ParseBracedRawText();
            }

            EnterDepth();
            try
            {
                var rows = new List<List<MathNode>>();
                var currentRow = new List<MathNode>();

                while (true)
                {
                    List<MathNode> cellNodes = ParseSequence(StopCondition.EnvironmentCell, envName);
                    currentRow.Add(RegisterNode(new RowNode(cellNodes)));

                    SkipWhitespace();
                    if (_pos >= _input.Length)
                    {
                        throw CreateParseError($"Unclosed environment '\\begin{{{envName}}}'.");
                    }

                    if (_input[_pos] == '&')
                    {
                        _pos++;
                        continue;
                    }

                    if (_input[_pos] == '\\')
                    {
                        string nextCmd = PeekCommandName();
                        if (nextCmd == "\\")
                        {
                            ConsumeCommand();
                            SkipOptionalBracketArg();
                            rows.Add(currentRow);
                            currentRow = [];
                            continue;
                        }

                        if (nextCmd == "end")
                        {
                            ConsumeCommand();
                            string endName = ParseBracedRawText().Trim();
                            if (!string.Equals(endName, envName, StringComparison.Ordinal))
                            {
                                throw CreateParseError($"Mismatched environment '\\end{{{endName}}}' for '\\begin{{{envName}}}'.");
                            }
                            rows.Add(currentRow);
                            break;
                        }
                    }

                    throw CreateParseError($"Unexpected token inside environment '{envName}' at position {_pos}.");
                }

                MathNode tableNode = RegisterNode(new TableNode(rows));
                if (delimiters.Left is not null || delimiters.Right is not null)
                {
                    return RegisterNode(new FencedNode(delimiters.Left, delimiters.Right, [tableNode]));
                }
                return tableNode;
            }
            finally
            {
                ExitDepth();
            }
        }

        private MathNode EnsureRowNode(MathNode node)
            => node is RowNode ? node : RegisterNode(new RowNode([node]));
    }

    private enum StopCondition
    {
        EndOfInput,
        CloseBrace,
        RightDelimiter,
        EnvironmentCell,
    }

    private abstract class MathNode
    {
        public virtual bool DefaultUsesLimits => false;
        public abstract void WriteTo(StringBuilder sb);
    }

    private sealed class TokenNode(string tag, string text, bool defaultUsesLimits = false) : MathNode
    {
        public override bool DefaultUsesLimits => defaultUsesLimits;

        public void WriteTo(StringBuilder sb, string? mathVariant = null)
        {
            sb.Append('<').Append(tag);
            if (mathVariant is not null)
            {
                sb.Append(" mathvariant=\"").Append(mathVariant).Append('"');
            }
            sb.Append('>');
            sb.Append(SecurityElement.Escape(text));
            sb.Append("</").Append(tag).Append('>');
        }

        public override void WriteTo(StringBuilder sb) => WriteTo(sb, mathVariant: null);
    }

    private sealed class RawMathMlNode(string xml) : MathNode
    {
        public override void WriteTo(StringBuilder sb) => sb.Append(xml);
    }

    private sealed class RowNode(List<MathNode> children) : MathNode
    {
        public override void WriteTo(StringBuilder sb)
        {
            sb.Append("<mrow>");
            foreach (MathNode child in children)
            {
                child.WriteTo(sb);
            }
            sb.Append("</mrow>");
        }
    }

    private sealed class ScriptedNode(MathNode baseAtom, MathNode? sub, MathNode? sup, bool useLimits) : MathNode
    {
        public override void WriteTo(StringBuilder sb)
        {
            string tag = (useLimits, sub is not null, sup is not null) switch
            {
                (true, true, true) => "munderover",
                (true, true, false) => "munder",
                (true, false, true) => "mover",
                (false, true, true) => "msubsup",
                (false, true, false) => "msub",
                (false, false, true) => "msup",
                _ => throw new InvalidOperationException("ScriptedNode requires at least one script."),
            };

            sb.Append('<').Append(tag).Append('>');
            baseAtom.WriteTo(sb);
            if (sub is not null)
            {
                WriteWrappedRow(sb, sub);
            }
            if (sup is not null)
            {
                WriteWrappedRow(sb, sup);
            }
            sb.Append("</").Append(tag).Append('>');
        }
    }

    private sealed class FractionNode(MathNode numerator, MathNode denominator, bool lineThicknessZero) : MathNode
    {
        public override void WriteTo(StringBuilder sb)
        {
            sb.Append(lineThicknessZero ? "<mfrac linethickness=\"0\">" : "<mfrac>");
            numerator.WriteTo(sb);
            denominator.WriteTo(sb);
            sb.Append("</mfrac>");
        }
    }

    private sealed class RadicalNode(MathNode radicand, MathNode? degree) : MathNode
    {
        public override void WriteTo(StringBuilder sb)
        {
            if (degree is null)
            {
                sb.Append("<msqrt>");
                radicand.WriteTo(sb);
                sb.Append("</msqrt>");
            }
            else
            {
                sb.Append("<mroot>");
                WriteWrappedRow(sb, radicand);
                WriteWrappedRow(sb, degree);
                sb.Append("</mroot>");
            }
        }
    }

    private sealed class OverUnderNode(MathNode baseNode, MathNode scriptNode, bool isOver, bool isAccent = false) : MathNode
    {
        public override void WriteTo(StringBuilder sb)
        {
            string tag = isOver ? "mover" : "munder";
            string attr = isAccent ? (isOver ? " accent=\"true\"" : " accentunder=\"true\"") : string.Empty;
            sb.Append('<').Append(tag).Append(attr).Append('>');
            baseNode.WriteTo(sb);
            scriptNode.WriteTo(sb);
            sb.Append("</").Append(tag).Append('>');
        }
    }

    private sealed class FencedNode(string? left, string? right, List<MathNode> inner) : MathNode
    {
        public override void WriteTo(StringBuilder sb)
        {
            sb.Append("<mrow>");
            if (left is not null)
            {
                sb.Append("<mo>").Append(SecurityElement.Escape(left)).Append("</mo>");
            }
            foreach (MathNode child in inner)
            {
                child.WriteTo(sb);
            }
            if (right is not null)
            {
                sb.Append("<mo>").Append(SecurityElement.Escape(right)).Append("</mo>");
            }
            sb.Append("</mrow>");
        }
    }

    private sealed class TableNode(List<List<MathNode>> rows) : MathNode
    {
        public override void WriteTo(StringBuilder sb)
        {
            sb.Append("<mtable>");
            foreach (List<MathNode> row in rows)
            {
                sb.Append("<mtr>");
                foreach (MathNode cell in row)
                {
                    sb.Append("<mtd>");
                    cell.WriteTo(sb);
                    sb.Append("</mtd>");
                }
                sb.Append("</mtr>");
            }
            sb.Append("</mtable>");
        }
    }

    private sealed class StyleNode(MathNode inner, bool? displayStyle, string? mathVariant) : MathNode
    {
        public override void WriteTo(StringBuilder sb)
        {
            if (displayStyle is null && mathVariant is not null)
            {
                if (inner is TokenNode tokenNode)
                {
                    tokenNode.WriteTo(sb, mathVariant);
                    return;
                }

                sb.Append("<mrow mathvariant=\"").Append(mathVariant).Append("\">");
                inner.WriteTo(sb);
                sb.Append("</mrow>");
                return;
            }

            sb.Append("<mstyle");
            if (displayStyle.HasValue)
            {
                sb.Append(displayStyle.Value ? " displaystyle=\"true\"" : " displaystyle=\"false\"");
            }
            if (mathVariant is not null)
            {
                sb.Append(" mathvariant=\"").Append(mathVariant).Append('"');
            }
            sb.Append('>');
            inner.WriteTo(sb);
            sb.Append("</mstyle>");
        }
    }

    private static void WriteWrappedRow(StringBuilder sb, MathNode node)
    {
        if (node is RowNode)
        {
            node.WriteTo(sb);
        }
        else
        {
            sb.Append("<mrow>");
            node.WriteTo(sb);
            sb.Append("</mrow>");
        }
    }
}
