using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace JocysCom.AudioMirror.Network;

/// <summary>
/// The access key, which the user types on a device that cannot scan, and the PC’s own key pair, whose public key’s
/// fingerprint the QR code carries, so that a listener can tell it reached this PC. Both are kept in the settings
/// encrypted for the Windows user, so a copy of the settings file reveals neither.
/// </summary>
internal static class ListenerKeys
{
	/// <summary>
	/// Crockford’s base 32 letters: no I, L, O or U, which are easy to misread. A key has <see cref="KeySymbols"/> of them, 130
	/// random bits, too many to guess.
	/// </summary>
	private const string Symbols = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

	private const int KeySymbols = 26;

	/// <summary>Characters that group a key for reading, and do not count: spaces and dashes. The page leaves out the same.</summary>
	private const string Separators = " \t\u00A0-";

	/// <summary>The fewest characters a key the user types may have, separators left out: player.js has the same number.</summary>
	public const int ShortestKey = 8;

	/// <summary>The most characters a key the user types may have, separators left out.</summary>
	public const int LongestKey = 32;

	/// <summary>Bits of guessing below which <see cref="Strength"/> calls a key weak, and from which strong.</summary>
	public const double FairBits = 40, StrongBits = 60;

	/// <summary>
	/// Passwords, words and rows of keys people use most, as <see cref="WithoutDisguise"/> reads them.
	/// </summary>
	private static readonly string[] CommonPasswords = new[]
	{
		"password", "passwort", "qwerty", "qwertz", "azerty", "asdfgh", "zxcvbn", "1qaz2wsx", "qazwsx", "1q2w3e", "iloveyou",
		"admin", "welcome", "letmein", "monkey", "dragon", "football", "baseball", "sunshine", "princess", "secret", "master",
		"shadow", "audiomirror",
	}.Select(word => WithoutDisguise(Normalize(word))).ToArray();

	/// <summary>What may be words or names: four letters or more in a row, all small after the first, or all capitals.</summary>
	private static readonly Regex Words = new(@"\p{L}[\p{Ll}\p{Lo}]{3,}|\p{Lu}{4,}");

	private static readonly Regex Year = new("(?:19|20)[0-9]{2}");

	/// <summary>A key as <see cref="NewAccessKey"/> writes it: its letters are random, not words.</summary>
	private static readonly Regex OwnKey = new($"^(?:[{Symbols}]{{5}}-){{5}}[{Symbols}]$");

	/// <summary>A new random access key, in groups of five for typing: “ABCDE-FGHJK-MNPQR-STVWX-YZ012-3”.</summary>
	public static string NewAccessKey()
	{
		var bytes = RandomBytes(KeySymbols);
		var text = new StringBuilder();
		for (var i = 0; i < KeySymbols; i++)
		{
			if (i > 0 && i % 5 == 0)
				text.Append('-');
			text.Append(Symbols[bytes[i] & 31]);
		}
		return text.ToString();
	}

	/// <summary>
	/// A key the user typed: a password of their own, any letters, digits and signs, kept as typed without the spaces round it.
	/// Only what <see cref="Normalize"/> reads in it counts.
	/// </summary>
	/// <returns>Null when the text cannot be a key, with the reason: a control character, or too few or too many characters.</returns>
	public static string? ParseTyped(string text, out string? problem)
	{
		text = text.Trim();
		var broken = text.Any(c => char.IsControl(c) && c != '\t') || !IsWellFormed(text);
		var length = broken ? 0 : Normalize(text).Length;
		problem = broken ? "A key cannot have control characters, or half of a character."
			: length < ShortestKey ? $"That key is too short: a key needs at least {ShortestKey} characters."
			: length > LongestKey ? $"That key is too long: a key may have at most {LongestKey} characters."
			: null;
		return problem is null ? text : null;
	}

	/// <summary>
	/// The key as both sides use it, so that it works however it was typed on a device: spaces and dashes are left out, small
	/// letters count as capitals, O as 0, and I or L as 1; every other character counts as it is. A key Audio Mirror made comes
	/// out as its 26 symbols. The listener’s page does the same.
	/// </summary>
	public static string Normalize(string key) => new(WithoutSeparators(key).Select(c =>
	{
		// Only a to z: the page and .NET agree on no other letter’s capital.
		var upper = c >= 'a' && c <= 'z' ? (char)(c - 'a' + 'A') : c;
		return upper switch { 'O' => '0', 'I' => '1', 'L' => '1', _ => upper };
	}).ToArray());

	/// <summary>The characters of the key that count, composed, as keyboards type accented letters.</summary>
	private static string WithoutSeparators(string key)
		// Half a character, which no key has, is left as it is.
		=> new((IsWellFormed(key) ? key.Normalize(NormalizationForm.FormC) : key).Where(c => Separators.IndexOf(c) < 0).ToArray());

	/// <summary>
	/// About how many bits of guessing the key takes. Each character is worth as many bits as the kinds of character the key mixes
	/// allow (digits, letters, signs, other letters), but what whoever guesses tries first is worth less: a letter of a word two
	/// bits, a year as much as one character, one of the commonest passwords eight bits, and a character that repeats, as in AAA or
	/// XY7XY7, or steps, as in 123, a quarter. A rough guide, as every password meter is: a key Audio Mirror makes has about 130.
	/// </summary>
	public static double Strength(string key)
	{
		var typed = WithoutSeparators(key);
		var text = Normalize(key);
		// 23 letters, as Normalize makes digits of O, I and L.
		var pool = (text.Any(c => c >= '0' && c <= '9') ? 10 : 0) + (text.Any(c => c >= 'A' && c <= 'Z') ? 23 : 0)
			+ (text.Any(c => c > ' ' && c < 127 && !char.IsLetterOrDigit(c)) ? 32 : 0) + (text.Any(c => c > 127) ? 100 : 0);
		if (pool == 0)
			return 0;
		var full = Math.Log(pool, 2);
		var bits = text.Select((c, i) => i > 0 && Math.Abs(c - text[i - 1]) <= 1
			|| i > 2 && text.IndexOf(text.Substring(i - 2, 3), 0, i, StringComparison.Ordinal) >= 0 ? full / 4 : full).ToArray();
		void Limit(int start, int length, double most)
		{
			if (bits.Skip(start).Take(length).Sum() <= most)
				return;
			Array.Clear(bits, start, length);
			bits[start] = most;
		}
		if (!OwnKey.IsMatch(key))
			foreach (Match word in Words.Matches(typed))
				Limit(word.Index, word.Length, word.Length * 2);
		foreach (Match year in Year.Matches(typed))
			Limit(year.Index, year.Length, full);
		var plain = WithoutDisguise(text);
		foreach (var password in CommonPasswords)
			if (plain.IndexOf(password, StringComparison.Ordinal) is >= 0 and var start)
				Limit(start, password.Length, 8);
		return bits.Sum();
	}

	/// <summary>
	/// The normalized key with the signs and digits that look like letters turned back into them: p@ssw0rd hides no word. O, I and L
	/// stay the digits that Normalize makes of them.
	/// </summary>
	private static string WithoutDisguise(string text) => new(text.Select(c => c switch
	{
		'@' or '4' => 'A',
		'$' or '5' => 'S',
		'3' => 'E',
		'7' => 'T',
		'!' or '|' => '1',
		_ => c,
	}).ToArray());

	/// <summary>Whether every UTF-16 surrogate in the text is one half of a whole character.</summary>
	private static bool IsWellFormed(string text)
	{
		for (var i = 0; i < text.Length; i++)
		{
			if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
				i++;
			else if (char.IsSurrogate(text[i]))
				return false;
		}
		return true;
	}

	/// <summary>A new private key for X25519: 32 random bytes.</summary>
	public static byte[] NewPrivateKey() => RandomBytes(Nacl.KeyBytes);

	/// <summary>
	/// The fingerprint of the PC’s public key, as the QR code carries it: the first 16 bytes of its SHA-512 hash, in URL-safe
	/// base 64 without padding. The listener’s page computes the same from the key the PC sends.
	/// </summary>
	public static string Fingerprint(byte[] publicKey)
	{
		using var sha = SHA512.Create();
		var hash = sha.ComputeHash(publicKey);
		return ToBase64Url(hash.Take(16).ToArray());
	}

	/// <summary>URL-safe base 64 without padding.</summary>
	public static string ToBase64Url(byte[] bytes)
		=> Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

	/// <summary>Encrypts a secret for the Windows user, for the settings file.</summary>
	public static string Protect(byte[] secret)
		=> Convert.ToBase64String(ProtectedData.Protect(secret, null, DataProtectionScope.CurrentUser));

	/// <summary>
	/// The secret that <see cref="Protect"/> encrypted; null when there is none or it cannot be read, as when the settings
	/// file came from another Windows user or PC: a new one is made then.
	/// </summary>
	public static byte[]? Unprotect(string text)
	{
		if (string.IsNullOrEmpty(text))
			return null;
		try
		{
			return ProtectedData.Unprotect(Convert.FromBase64String(text), null, DataProtectionScope.CurrentUser);
		}
		catch (Exception ex) when (ex is CryptographicException || ex is FormatException)
		{
			return null;
		}
	}

	public static byte[] RandomBytes(int count)
	{
		var bytes = new byte[count];
		using var random = RandomNumberGenerator.Create();
		random.GetBytes(bytes);
		return bytes;
	}
}
