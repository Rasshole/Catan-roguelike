using System;
using System.Security.Cryptography;
using System.Text;

namespace CatanRoguelike.Core.Net
{
    /// <summary>6-character join codes (no ambiguous 0/O or 1/I/L) used by every transport.</summary>
    public static class JoinCodes
    {
        public const int Length = 6;
        public const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

        public static string New()
        {
            var chars = new char[Length];
            var bytes = new byte[Length];
            RandomNumberGenerator.Fill(bytes);
            for (int i = 0; i < Length; i++)
                chars[i] = Alphabet[bytes[i] % Alphabet.Length];
            return new string(chars);
        }

        public static string Normalize(string code)
        {
            if (string.IsNullOrWhiteSpace(code))
                return "";
            var sb = new StringBuilder(Length);
            foreach (char raw in code.Trim().ToUpperInvariant())
            {
                char c = raw;
                if (c == '0') c = 'O';
                if (c == '1' || c == 'I' || c == 'L')
                    continue;
                if (c == '-' || c == ' ')
                    continue;
                if (Alphabet.IndexOf(c) < 0)
                    continue;
                sb.Append(c);
                if (sb.Length == Length)
                    break;
            }

            return sb.ToString();
        }

        public static bool IsValid(string code)
        {
            var n = Normalize(code);
            return n.Length == Length;
        }
    }
}
