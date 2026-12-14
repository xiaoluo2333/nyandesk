using System.Security.Cryptography;

namespace NyanDesk.Server.Crypto;

/// <summary>
/// Generates 114-character server keys. Every key carries at least one digit, one
/// uppercase letter, one lowercase letter and one special character from
/// <see cref="SpecialCharacters"/>, and is shuffled so the guaranteed characters
/// are not positionally predictable.
/// </summary>
public static class ServerKeyGenerator
{
    /// <summary>Length of a generated server key.</summary>
    public const int KeyLength = 114;

    /// <summary>Special characters that must appear at least once in a key.</summary>
    public const string SpecialCharacters = "@*#$%&!?";

    private const string Uppercase = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string Lowercase = "abcdefghijklmnopqrstuvwxyz";
    private const string Digits = "0123456789";
    private const string Alphabet = Uppercase + Lowercase + Digits + SpecialCharacters;

    /// <summary>Creates a random key from the platform CSPRNG.</summary>
    public static string Generate()
    {
        Span<char> key = stackalloc char[KeyLength];

        // Seed one character of every required class, then fill the rest from the
        // full alphabet and shuffle so the seeded characters move around.
        key[0] = PickCharacter(Digits);
        key[1] = PickCharacter(Uppercase);
        key[2] = PickCharacter(Lowercase);
        key[3] = PickCharacter(SpecialCharacters);
        for (int i = 4; i < KeyLength; i++)
        {
            key[i] = PickCharacter(Alphabet);
        }

        for (int i = KeyLength - 1; i > 0; i--)
        {
            int j = RandomNumberGenerator.GetInt32(i + 1);
            (key[i], key[j]) = (key[j], key[i]);
        }

        return new string(key);
    }

    private static char PickCharacter(string alphabet) => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
}
