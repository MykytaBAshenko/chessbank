namespace ChessBank.ChessRoomService.Engine;

public sealed record ChessMoveResult(
    string NewFen,
    string MoveUci,
    bool IsCheck,
    bool IsCheckmate,
    bool IsStalemate,
    bool IsDraw,
    string NextTurn,
    string? GameOverReason);

public sealed record LegalMove(string From, string To, string? Promotion = null);

public static class ChessEngine
{
    public const string InitialFen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";

    private sealed class BoardState
    {
        public char[,] Grid = new char[8, 8];
        public char Turn = 'w';
        public string Castling = "KQkq";
        public string EnPassant = "-";
        public int HalfMoveClock;
        public int FullMoveNumber = 1;

        public BoardState Clone()
        {
            var copy = new BoardState
            {
                Turn = Turn,
                Castling = Castling,
                EnPassant = EnPassant,
                HalfMoveClock = HalfMoveClock,
                FullMoveNumber = FullMoveNumber
            };
            Array.Copy(Grid, copy.Grid, Grid.Length);
            return copy;
        }
    }

    public static ChessMoveResult ApplyMove(string fen, string fromSq, string toSq, string? promotion = null)
    {
        var state = ParseFen(fen);
        var from = ParseSquare(fromSq);
        var to = ParseSquare(toSq);
        var promo = string.IsNullOrWhiteSpace(promotion) ? (char?)null : char.ToLowerInvariant(promotion.Trim()[0]);

        var legalMoves = GenerateLegalMoves(state);
        var match = legalMoves.FirstOrDefault(m =>
            m.FromRow == from.row && m.FromCol == from.col &&
            m.ToRow == to.row && m.ToCol == to.col &&
            (m.Promotion is null || m.Promotion == (promo ?? 'q')));

        if (match is null)
        {
            throw new InvalidOperationException($"Illegal chess move: {fromSq}->{toSq}");
        }

        var next = ApplyRawMove(state, match);
        var nextLegal = GenerateLegalMoves(next);
        var inCheck = IsKingInCheck(next, next.Turn);
        var isCheckmate = inCheck && nextLegal.Count == 0;
        var isStalemate = !inCheck && nextLegal.Count == 0;
        var isDraw = isStalemate || next.HalfMoveClock >= 100 || IsInsufficientMaterial(next);

        string? reason = null;
        if (isCheckmate) reason = "Checkmate";
        else if (isStalemate) reason = "Stalemate";
        else if (next.HalfMoveClock >= 100) reason = "FiftyMoveRule";
        else if (IsInsufficientMaterial(next)) reason = "InsufficientMaterial";

        var uci = $"{fromSq.ToLowerInvariant()}{toSq.ToLowerInvariant()}{(match.Promotion.HasValue ? match.Promotion.Value.ToString() : "")}";
        return new ChessMoveResult(
            SerializeFen(next),
            uci,
            inCheck,
            isCheckmate,
            isStalemate,
            isDraw,
            next.Turn == 'w' ? "White" : "Black",
            reason);
    }

    public static List<LegalMove> GetLegalMoves(string fen)
    {
        var state = ParseFen(fen);
        return GenerateLegalMoves(state)
            .Select(m => new LegalMove(FormatSquare(m.FromRow, m.FromCol), FormatSquare(m.ToRow, m.ToCol), m.Promotion?.ToString()))
            .ToList();
    }

    private sealed record InternalMove(int FromRow, int FromCol, int ToRow, int ToCol, char? Promotion = null);

    private static (int row, int col) ParseSquare(string sq)
    {
        if (string.IsNullOrWhiteSpace(sq) || sq.Length != 2)
            throw new ArgumentException($"Invalid square: {sq}");
        var col = char.ToLowerInvariant(sq[0]) - 'a';
        var rank = sq[1] - '1';
        var row = 7 - rank;
        if (row is < 0 or > 7 || col is < 0 or > 7)
            throw new ArgumentException($"Square out of bounds: {sq}");
        return (row, col);
    }

    private static string FormatSquare(int row, int col) => $"{(char)('a' + col)}{8 - row}";

    private static BoardState ParseFen(string fen)
    {
        var parts = fen.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 4) throw new ArgumentException("Invalid FEN string.");

        var state = new BoardState
        {
            Turn = parts[1] == "b" ? 'b' : 'w',
            Castling = parts[2],
            EnPassant = parts[3],
            HalfMoveClock = parts.Length > 4 && int.TryParse(parts[4], out var hm) ? hm : 0,
            FullMoveNumber = parts.Length > 5 && int.TryParse(parts[5], out var fm) ? fm : 1
        };

        var rows = parts[0].Split('/');
        if (rows.Length != 8) throw new ArgumentException("Invalid FEN board.");

        for (var r = 0; r < 8; r++)
        {
            var c = 0;
            foreach (var ch in rows[r])
            {
                if (char.IsDigit(ch))
                {
                    var empty = ch - '0';
                    for (var k = 0; k < empty; k++) state.Grid[r, c++] = '.';
                }
                else
                {
                    state.Grid[r, c++] = ch;
                }
            }
        }
        return state;
    }

    private static string SerializeFen(BoardState s)
    {
        var sb = new System.Text.StringBuilder();
        for (var r = 0; r < 8; r++)
        {
            var empty = 0;
            for (var c = 0; c < 8; c++)
            {
                if (s.Grid[r, c] == '.')
                {
                    empty++;
                }
                else
                {
                    if (empty > 0) { sb.Append(empty); empty = 0; }
                    sb.Append(s.Grid[r, c]);
                }
            }
            if (empty > 0) sb.Append(empty);
            if (r < 7) sb.Append('/');
        }
        sb.Append($" {s.Turn} {(string.IsNullOrEmpty(s.Castling) ? "-" : s.Castling)} {s.EnPassant} {s.HalfMoveClock} {s.FullMoveNumber}");
        return sb.ToString();
    }

    private static bool IsWhitePiece(char p) => p != '.' && char.IsUpper(p);
    private static bool IsOwnPiece(char p, char turn) => p != '.' && (turn == 'w' ? char.IsUpper(p) : char.IsLower(p));
    private static bool IsEnemyPiece(char p, char turn) => p != '.' && (turn == 'w' ? char.IsLower(p) : char.IsUpper(p));

    private static List<InternalMove> GenerateLegalMoves(BoardState state)
    {
        var pseudo = GeneratePseudoMoves(state);
        var legal = new List<InternalMove>(pseudo.Count);
        foreach (var m in pseudo)
        {
            var next = ApplyRawMove(state, m);
            if (!IsKingInCheck(next, state.Turn))
            {
                legal.Add(m);
            }
        }
        return legal;
    }

    private static List<InternalMove> GeneratePseudoMoves(BoardState s)
    {
        var moves = new List<InternalMove>();
        for (var r = 0; r < 8; r++)
        {
            for (var c = 0; c < 8; c++)
            {
                var p = s.Grid[r, c];
                if (!IsOwnPiece(p, s.Turn)) continue;
                switch (char.ToLowerInvariant(p))
                {
                    case 'p': AddPawnMoves(s, r, c, moves); break;
                    case 'n': AddKnightMoves(s, r, c, moves); break;
                    case 'b': AddSlidingMoves(s, r, c, moves, new[] { (-1, -1), (-1, 1), (1, -1), (1, 1) }); break;
                    case 'r': AddSlidingMoves(s, r, c, moves, new[] { (-1, 0), (1, 0), (0, -1), (0, 1) }); break;
                    case 'q': AddSlidingMoves(s, r, c, moves, new[] { (-1, -1), (-1, 1), (1, -1), (1, 1), (-1, 0), (1, 0), (0, -1), (0, 1) }); break;
                    case 'k': AddKingMoves(s, r, c, moves); break;
                }
            }
        }
        return moves;
    }

    private static void AddPawnMoves(BoardState s, int r, int c, List<InternalMove> moves)
    {
        var dir = s.Turn == 'w' ? -1 : 1;
        var startRow = s.Turn == 'w' ? 6 : 1;
        var promoRow = s.Turn == 'w' ? 0 : 7;

        var nr = r + dir;
        if (nr is >= 0 and <= 7 && s.Grid[nr, c] == '.')
        {
            AddPawnStep(r, c, nr, c, promoRow, moves);
            if (r == startRow && s.Grid[r + 2 * dir, c] == '.')
            {
                moves.Add(new InternalMove(r, c, r + 2 * dir, c));
            }
        }

        foreach (var dc in new[] { -1, 1 })
        {
            var nc = c + dc;
            if (nr is < 0 or > 7 || nc is < 0 or > 7) continue;
            if (IsEnemyPiece(s.Grid[nr, nc], s.Turn))
            {
                AddPawnStep(r, c, nr, nc, promoRow, moves);
            }
            else if (s.EnPassant != "-" && FormatSquare(nr, nc) == s.EnPassant)
            {
                moves.Add(new InternalMove(r, c, nr, nc));
            }
        }
    }

    private static void AddPawnStep(int r, int c, int nr, int nc, int promoRow, List<InternalMove> moves)
    {
        if (nr == promoRow)
        {
            foreach (var promo in new[] { 'q', 'r', 'b', 'n' })
                moves.Add(new InternalMove(r, c, nr, nc, promo));
        }
        else
        {
            moves.Add(new InternalMove(r, c, nr, nc));
        }
    }

    private static void AddKnightMoves(BoardState s, int r, int c, List<InternalMove> moves)
    {
        int[] dr = { -2, -2, -1, -1, 1, 1, 2, 2 };
        int[] dc = { -1, 1, -2, 2, -2, 2, -1, 1 };
        for (var i = 0; i < 8; i++)
        {
            var nr = r + dr[i];
            var nc = c + dc[i];
            if (nr is >= 0 and <= 7 && nc is >= 0 and <= 7 && !IsOwnPiece(s.Grid[nr, nc], s.Turn))
                moves.Add(new InternalMove(r, c, nr, nc));
        }
    }

    private static void AddSlidingMoves(BoardState s, int r, int c, List<InternalMove> moves, (int dr, int dc)[] dirs)
    {
        foreach (var (dr, dc) in dirs)
        {
            var nr = r + dr;
            var nc = c + dc;
            while (nr is >= 0 and <= 7 && nc is >= 0 and <= 7)
            {
                var target = s.Grid[nr, nc];
                if (target == '.')
                {
                    moves.Add(new InternalMove(r, c, nr, nc));
                }
                else
                {
                    if (IsEnemyPiece(target, s.Turn))
                        moves.Add(new InternalMove(r, c, nr, nc));
                    break;
                }
                nr += dr;
                nc += dc;
            }
        }
    }

    private static void AddKingMoves(BoardState s, int r, int c, List<InternalMove> moves)
    {
        for (var dr = -1; dr <= 1; dr++)
        {
            for (var dc = -1; dc <= 1; dc++)
            {
                if (dr == 0 && dc == 0) continue;
                var nr = r + dr;
                var nc = c + dc;
                if (nr is >= 0 and <= 7 && nc is >= 0 and <= 7 && !IsOwnPiece(s.Grid[nr, nc], s.Turn))
                    moves.Add(new InternalMove(r, c, nr, nc));
            }
        }

        // Castling
        var enemy = s.Turn == 'w' ? 'b' : 'w';
        if (s.Turn == 'w' && r == 7 && c == 4 && !IsSquareAttacked(s, 7, 4, enemy))
        {
            if (s.Castling.Contains('K') && s.Grid[7, 5] == '.' && s.Grid[7, 6] == '.' && s.Grid[7, 7] == 'R'
                && !IsSquareAttacked(s, 7, 5, enemy) && !IsSquareAttacked(s, 7, 6, enemy))
                moves.Add(new InternalMove(7, 4, 7, 6));
            if (s.Castling.Contains('Q') && s.Grid[7, 3] == '.' && s.Grid[7, 2] == '.' && s.Grid[7, 1] == '.' && s.Grid[7, 0] == 'R'
                && !IsSquareAttacked(s, 7, 3, enemy) && !IsSquareAttacked(s, 7, 2, enemy))
                moves.Add(new InternalMove(7, 4, 7, 2));
        }
        else if (s.Turn == 'b' && r == 0 && c == 4 && !IsSquareAttacked(s, 0, 4, enemy))
        {
            if (s.Castling.Contains('k') && s.Grid[0, 5] == '.' && s.Grid[0, 6] == '.' && s.Grid[0, 7] == 'r'
                && !IsSquareAttacked(s, 0, 5, enemy) && !IsSquareAttacked(s, 0, 6, enemy))
                moves.Add(new InternalMove(0, 4, 0, 6));
            if (s.Castling.Contains('q') && s.Grid[0, 3] == '.' && s.Grid[0, 2] == '.' && s.Grid[0, 1] == '.' && s.Grid[0, 0] == 'r'
                && !IsSquareAttacked(s, 0, 3, enemy) && !IsSquareAttacked(s, 0, 2, enemy))
                moves.Add(new InternalMove(0, 4, 0, 2));
        }
    }

    private static BoardState ApplyRawMove(BoardState s, InternalMove m)
    {
        var next = s.Clone();
        var piece = next.Grid[m.FromRow, m.FromCol];
        var captured = next.Grid[m.ToRow, m.ToCol];
        var lower = char.ToLowerInvariant(piece);

        // En passant capture
        if (lower == 'p' && m.FromCol != m.ToCol && captured == '.')
        {
            next.Grid[m.FromRow, m.ToCol] = '.';
            captured = s.Turn == 'w' ? 'p' : 'P';
        }

        next.Grid[m.FromRow, m.FromCol] = '.';
        if (m.Promotion.HasValue)
        {
            next.Grid[m.ToRow, m.ToCol] = s.Turn == 'w' ? char.ToUpperInvariant(m.Promotion.Value) : m.Promotion.Value;
        }
        else
        {
            next.Grid[m.ToRow, m.ToCol] = piece;
        }

        // Castling rook move
        if (lower == 'k' && Math.Abs(m.ToCol - m.FromCol) == 2)
        {
            if (m.ToCol == 6)
            {
                next.Grid[m.FromRow, 5] = next.Grid[m.FromRow, 7];
                next.Grid[m.FromRow, 7] = '.';
            }
            else if (m.ToCol == 2)
            {
                next.Grid[m.FromRow, 3] = next.Grid[m.FromRow, 0];
                next.Grid[m.FromRow, 0] = '.';
            }
        }

        // Update castling rights
        var castling = next.Castling.Replace("-", "");
        if (piece == 'K') castling = castling.Replace("K", "").Replace("Q", "");
        if (piece == 'k') castling = castling.Replace("k", "").Replace("q", "");
        if (m.FromRow == 7 && m.FromCol == 7 || m.ToRow == 7 && m.ToCol == 7) castling = castling.Replace("K", "");
        if (m.FromRow == 7 && m.FromCol == 0 || m.ToRow == 7 && m.ToCol == 0) castling = castling.Replace("Q", "");
        if (m.FromRow == 0 && m.FromCol == 7 || m.ToRow == 0 && m.ToCol == 7) castling = castling.Replace("k", "");
        if (m.FromRow == 0 && m.FromCol == 0 || m.ToRow == 0 && m.ToCol == 0) castling = castling.Replace("q", "");
        next.Castling = string.IsNullOrEmpty(castling) ? "-" : castling;

        // Update en passant square
        if (lower == 'p' && Math.Abs(m.ToRow - m.FromRow) == 2)
        {
            next.EnPassant = FormatSquare((m.FromRow + m.ToRow) / 2, m.FromCol);
        }
        else
        {
            next.EnPassant = "-";
        }

        next.HalfMoveClock = (lower == 'p' || captured != '.') ? 0 : next.HalfMoveClock + 1;
        if (s.Turn == 'b') next.FullMoveNumber++;
        next.Turn = s.Turn == 'w' ? 'b' : 'w';
        return next;
    }

    private static bool IsKingInCheck(BoardState s, char kingSide)
    {
        var kingChar = kingSide == 'w' ? 'K' : 'k';
        for (var r = 0; r < 8; r++)
        {
            for (var c = 0; c < 8; c++)
            {
                if (s.Grid[r, c] == kingChar)
                    return IsSquareAttacked(s, r, c, kingSide == 'w' ? 'b' : 'w');
            }
        }
        return false;
    }

    private static bool IsSquareAttacked(BoardState s, int targetR, int targetC, char bySide)
    {
        // Pawns
        var pawnDir = bySide == 'w' ? 1 : -1;
        var enemyPawn = bySide == 'w' ? 'P' : 'p';
        foreach (var dc in new[] { -1, 1 })
        {
            var pr = targetR + pawnDir;
            var pc = targetC + dc;
            if (pr is >= 0 and <= 7 && pc is >= 0 and <= 7 && s.Grid[pr, pc] == enemyPawn)
                return true;
        }

        // Knights
        var enemyKnight = bySide == 'w' ? 'N' : 'n';
        int[] kdr = { -2, -2, -1, -1, 1, 1, 2, 2 };
        int[] kdc = { -1, 1, -2, 2, -2, 2, -1, 1 };
        for (var i = 0; i < 8; i++)
        {
            var nr = targetR + kdr[i];
            var nc = targetC + kdc[i];
            if (nr is >= 0 and <= 7 && nc is >= 0 and <= 7 && s.Grid[nr, nc] == enemyKnight)
                return true;
        }

        // King
        var enemyKing = bySide == 'w' ? 'K' : 'k';
        for (var dr = -1; dr <= 1; dr++)
        {
            for (var dc = -1; dc <= 1; dc++)
            {
                if (dr == 0 && dc == 0) continue;
                var nr = targetR + dr;
                var nc = targetC + dc;
                if (nr is >= 0 and <= 7 && nc is >= 0 and <= 7 && s.Grid[nr, nc] == enemyKing)
                    return true;
            }
        }

        // Orthogonal sliders (Rook/Queen)
        var enemyRook = bySide == 'w' ? 'R' : 'r';
        var enemyQueen = bySide == 'w' ? 'Q' : 'q';
        foreach (var (dr, dc) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
        {
            var nr = targetR + dr;
            var nc = targetC + dc;
            while (nr is >= 0 and <= 7 && nc is >= 0 and <= 7)
            {
                var p = s.Grid[nr, nc];
                if (p != '.')
                {
                    if (p == enemyRook || p == enemyQueen) return true;
                    break;
                }
                nr += dr;
                nc += dc;
            }
        }

        // Diagonal sliders (Bishop/Queen)
        var enemyBishop = bySide == 'w' ? 'B' : 'b';
        foreach (var (dr, dc) in new[] { (-1, -1), (-1, 1), (1, -1), (1, 1) })
        {
            var nr = targetR + dr;
            var nc = targetC + dc;
            while (nr is >= 0 and <= 7 && nc is >= 0 and <= 7)
            {
                var p = s.Grid[nr, nc];
                if (p != '.')
                {
                    if (p == enemyBishop || p == enemyQueen) return true;
                    break;
                }
                nr += dr;
                nc += dc;
            }
        }

        return false;
    }

    private static bool IsInsufficientMaterial(BoardState s)
    {
        var minors = new List<char>();
        for (var r = 0; r < 8; r++)
        {
            for (var c = 0; c < 8; c++)
            {
                var p = char.ToLowerInvariant(s.Grid[r, c]);
                if (p is '.' or 'k') continue;
                if (p is 'p' or 'r' or 'q') return false;
                minors.Add(p);
            }
        }
        return minors.Count <= 1;
    }
}
