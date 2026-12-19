using JocysCom.AudioMirror.Network;

namespace JocysCom.AudioMirror.Tests;

/// <summary>
/// X25519 and secret boxes against published known answers, and secret boxes that were changed, are opened with another key
/// or nonce, or hold messages of many lengths. Nothing touches a device or the network.
/// </summary>
[TestClass]
public class NaclTests
{
	#region X25519

	/// <summary>
	/// RFC 7748 section 5.2 (https://www.rfc-editor.org/rfc/rfc7748#section-5.2). The second u-coordinate has its top bit set,
	/// which X25519 ignores.
	/// </summary>
	[TestMethod]
	[DataRow("a546e36bf0527c9d3b16154b82465edd62144c0ac1fc5a18506a2244ba449ac4",
		"e6db6867583030db3594c1a424b15f7c726624ec26b3353b10a903a6d0ab1c4c",
		"c3da55379de9c6908e94ea4df28d084f32eccf03491c71f754b4075577a28552")]
	[DataRow("4b66e9d4d1b4673c5ad22691957d6af5c11b6421e0ea01d42ca4169e7918ba0d",
		"e5210f12786811d3f4b7959d0538ae2c31dbe7106fc03c3efc4cd549c715a493",
		"95cbde9476e8907d7aade45cb4b873f88b595a68799fa152e6f8f7647aac7957")]
	public void ScalarMultMatchesRfc7748(string scalar, string point, string product)
	{
		Assert.AreEqual(product, ToHex(Nacl.ScalarMult(FromHex(scalar), FromHex(point))));
	}

	/// <summary>
	/// RFC 7748 section 5.2’s repeated test: k and u start as 9, then each time k becomes X25519(k, u) and u the old k. The
	/// value after a million times is left out, as it takes too long for a test run.
	/// </summary>
	[TestMethod]
	[DataRow(1, "422c8e7a6227d7bca1350b3e2bb7279f7897b87bb6854b783c60e80311ae3079")]
	[DataRow(1000, "684cf59ba83309552800ef566f2f4d3c1c3887c49360e3875f2eb94d99532c51")]
	public void RepeatedScalarMultMatchesRfc7748(int times, string result)
	{
		var k = FromHex("0900000000000000000000000000000000000000000000000000000000000000");
		var u = k;
		for (var i = 0; i < times; i++)
		{
			var next = Nacl.ScalarMult(k, u);
			u = k;
			k = next;
		}
		Assert.AreEqual(result, ToHex(k));
	}

	/// <summary>
	/// RFC 7748 section 6.1 (https://www.rfc-editor.org/rfc/rfc7748#section-6.1): Alice’s and Bob’s keys and the secret they
	/// share.
	/// </summary>
	[TestMethod]
	public void SharedSecretMatchesRfc7748()
	{
		var alicePrivate = FromHex("77076d0a7318a57d3c16c17251b26645df4c2f87ebc0992ab177fba51db92c2a");
		var bobPrivate = FromHex("5dab087e624a8a4b79e17f8b83800ee66f3bb1292618b6fd1c2f8b27ff88e0eb");
		const string alicePublic = "8520f0098930a754748b7ddcb43ef75a0dbf3a0d26381af4eba4a98eaa9b4e6a";
		const string bobPublic = "de9edb7d7b7dc1b4d35b61c2ece435373f8343c85b78674dadfc7e146f882b4f";
		const string shared = "4a5d9d5ba4ce2de1728e3bf480350f25e07e21c947d19e3376f09b3c1e161742";
		Assert.AreEqual(alicePublic, ToHex(Nacl.ScalarMultBase(alicePrivate)));
		Assert.AreEqual(bobPublic, ToHex(Nacl.ScalarMultBase(bobPrivate)));
		Assert.AreEqual(shared, ToHex(Nacl.ScalarMult(alicePrivate, FromHex(bobPublic))));
		Assert.AreEqual(shared, ToHex(Nacl.ScalarMult(bobPrivate, FromHex(alicePublic))));
	}

	#endregion

	#region Secret box

	/// <summary>
	/// The NaCl distribution’s secretbox test, tests/secretbox.c and tests/secretbox.out in nacl-20110221.tar.bz2
	/// (https://hyperelliptic.org/nacl/nacl-20110221.tar.bz2, linked from https://nacl.cr.yp.to/install.html): the key
	/// 'firstkey', its nonce and the 131-byte message of NaCl’s box example. NaCl’s box starts with 16 zero bytes, which
	/// nacl.secretbox leaves out, as does this box.
	/// </summary>
	private static readonly byte[] FirstKey = FromHex("1b27556473e985d462cd51197a9a46c76009549eac6474f206c4ee0844f68389");

	private static readonly byte[] FirstNonce = FromHex("69696ee955b62b73cd62bda875fc73d68219e0036b7a0b37");

	private static readonly byte[] FirstMessage = FromHex(
		"be075fc53c81f2d5cf141316ebeb0c7b5228c52a4c62cbd44b66849b64244ffce5ecbaaf33bd751a1ac728d45e6c61296cdc3c01" +
		"233561f41db66cce314adb310e3be8250c46f06dceea3a7fa1348057e2f6556ad6b1318a024a838f21af1fde048977eb48f59ffd" +
		"4924ca1c60902e52f0a089bc76897040e082f937763848645e0705");

	private const string FirstBox =
		"f3ffc7703f9400e52a7dfb4b3d3305d98e993b9f48681273c29650ba32fc76ce48332ea7164d96a4476fb8c531a1186ac0dfc17c" +
		"98dce87b4da7f011ec48c97271d2c20f9b928fe2270d6fb863d51738b48eeee314a7cc8ab932164548e526ae90224368517acfea" +
		"bd6bb3732bc0e9da99832b61ca01b6de56244a9e88d5f9b37973f622a43d14a6599b1f654cb45a74e355a5";

	[TestMethod]
	public void SecretBoxMatchesNaCl()
	{
		var box = Nacl.SecretBox(FirstMessage, FirstNonce, FirstKey);
		Assert.AreEqual(FirstBox, ToHex(box));
		CollectionAssert.AreEqual(FirstMessage, Nacl.SecretBoxOpen(box, FirstNonce, FirstKey));
	}

	/// <summary>
	/// tweetnacl-js’s secretbox test vectors, made with Go’s nacl/secretbox: test/data/secretbox.random.js
	/// (https://github.com/dchest/tweetnacl-js/blob/master/test/data/secretbox.random.js), which holds key, nonce, message
	/// and box in base64 for messages of 0 to 767 bytes. These are its messages of 0, 1, 64 and 767 bytes.
	/// </summary>
	[TestMethod]
	[DataRow("givKPH4F/eDcIEUZcws1+BIWqcnx35Ul4qkA7Ilxj1c=", "crkCCNKADjatFscwlBoDjXw62dhwMNMp", "", "ebNFUe0iT6F8tkYMy5Cg2Q==",
		DisplayName = "0 bytes")]
	[DataRow("hHMQ5Z8jKNzdADMt+jxhYF5437On2tZcokdNX4h5nxI=", "qem0uDdL2JT2ObMjonw0UUqOfWTMg7le", "1Q==", "VJViVugBhKeaOvfSlHkTzUQ=",
		DisplayName = "1 byte")]
	[DataRow("kwECmyCqlutK+hzcFUBRJToH52S+RMqORuyLmNREf3g=", "bwu52x2tvb0peQdrOAnfcOq+9h0IMDeI",
		"gyT/CDos1mHR3tGBL0k0zwob/BlvLedRkaaa2aNKaHO2wZIy64bRwG9awAKRWYXgoJjG97kfTb+B0WAzgSVDBA==",
		"I+cJSdng2bKLIysdyJAY+TsENbKtJGGIopM4977m5x4QP5sv3T4LtD2dgvPTlzkF7aHItT8IiA5j68Heh0+3ISuPCy2CAtSzps143Se+P+U=",
		DisplayName = "64 bytes")]
	[DataRow("S9JdMUgxsyVEjyu25dQazMwHEbWECabrya8zEElq6Wg=", "5cxrib6FjMp+L1Co7UG+CUurLM353sk8",
		"72/DRI9CbC1UVg/L4/Q6z5FU3jKTIzL6extP6NA91DZsQxid+zkW4NviEaFyCdC+O0ihRCSHdFkAuUGrNRc99FJADyXKxB8gmXS6TmQqQZXjagNR" +
		"nJsSjTUEUJL4PGs807raH1CTliSmesSEhri9nzX7/sa9BF4UsOd2j/jsEJ7YXSwTy64QT8OlpghN3EubAiH7IDE3C5VQHk1anbAm9+zD0ad5huhk" +
		"MJU5871IXxCwPGssn+wTCfOrlMWnIxsic8Cn6PpSjPatItbH76yz5sfLg+BVz3YzALgT9v04MU7cDD5GIDFf8by6RWUJib4hzg2LyY6KEcDEXtaO" +
		"L1fzsVXWVLBIdrLUAmujHWAPBn5eSlCaE9SfZ+2DGscuaCyuS0oXk7DMxo10jdj5NF7IIEA3/oDvT2Vb3Sz2u/yEsfjXM2JRtlJLbF8gfHFUGtiZ" +
		"P71koO6FK7jpK1QgJhiiKS23HlWfyYLIiB5XsYjezojN+Pxr3fbtmAxSFuxRPJne6FOkX/WS0MIDdoxf9HeUTeXCRxIIv2bSIlgaGUARPZ+0zoeN" +
		"yc9K4qMJN8DzfVKa74nDPqQ0dGee7egHoZC6V1q3JsjKAEblzJUjfpb1rCLx9LQHR6oQHRikeOC0l5GiAzHJSzWb9XWczmC+k2bZ3P65p1C4Hn0O" +
		"YaRMfeYRm5vE4ve8TTRnZ+Z9YYG2riklWthURhzpttn992DKbTPLE4RaG9Fo6jTFTPuZcCBZAGcrqSM5pl5Of4flMI9+S5W+09NrUosaHzjRUMKn" +
		"iI7BbRl0wSTImkZzlbHf4ImqhOlWaqfIvIqtXR2gksmhIgdoCcgJPPYHBzyvPUK1pRqsc5uBp3tbp9srs1bNBuLguQDOv4w+WXiirVu9RCNZkPL9" +
		"pnoBUx+tuML6fKcIssqNCgtdhrdGciifoRC6MpSXEI4TQye/t7d1VqsYRUgvaMaEmC/sOTxLRLRbhwVS9xh7vjPBpQoDftBbfpKTC4KcCtwYEP4X" +
		"B5y0QEN09CBnbQY=",
		"4GRhghuLJqaA3lxM2G4nPEOZuEzirdZUk9+4J2mcx9OGKZA84JBDmomUpST0jCTVv2kWdiAv/TGpJiFWpdojB/85g3T5XUogNiFgWV/6d+UkPK1J" +
		"ATqKAKBtUNYBQp43Cg5HdCNDJXHLBmyY25IyseUzlah9znfUQg/5ARvLCHrwG8FrI+8j7ZZQN4iPaEWwA0VGXzQbaJgm4JIQQ8eCSbMFJJ8Oa19i" +
		"aBKlPXHCIvZOiru32KUFZh0jOy9O8SwU+zyFVaeF9wpbb9SV0j4dV4MDRPbqHbb+bj2XNE7tKWPp716PIPobFuB1+Z4OsM107AKfrLliALBZZKrb" +
		"63/IxFT9RYC/6Xei4nfHhhqv+4MLcslD7nPr1NtLOG7iyCNAQ+4vRCHzupmwguazPTOrxBuUYBePLzF44yVmCU94SM1bXvdRwf6XvpedEF0Q7LUE" +
		"hVaBCQYrk+zgCcg4b9+IjZSF1KLi7K/aOwZfOfXKzleNI66pb2+Ey0StVhw0U9gWUrDwGn8XChF/8c99csBkejUSV+voV0zVtuR2wzCjR5ZnaNvI" +
		"ZipWf/l5Iflg/egsHlOCWTAWwMyt1HUKIAk3pxljBE7tqKSax6buECmsh6d59tF5vd2+2wp8zER3wfSEfLj7lRTQ9FUc/4z8dZPOP6v7qKX9LwMD" +
		"64kM7iWGbJMUzd7L42+HNoBJgVyMvbq4MDV8iesXaGUab2Ad6Sfx9fzRUn/HtAsvKx3N/fHpUOnoZT5A/y3xkbUmLxFFqp6yih5LpZoXK4qf6GoY" +
		"lxZbuk+krkMD4UrsxH8of2gHHil6OQD0tOIkilMIHPeJFzGrlTvX5wl4sricArnDG/qEo9Bu7CR1KF7b9UgWcR5rUhPo9O6PR+OhnjDiPlOjBjoQ" +
		"2HKvIoLWsCMz8FkgYyNyosmW7OLJOaS8dF+IV8cRSBWQjToYtT6nB3KIKWEtAwtFvYJxFOtOQwNKtlmgLZGMDjEttdwieW+t6ZRj1fZ5tmybu2bB" +
		"IzJ74obL3lUaSyldnxBE116spRKw6rlgmT0U",
		DisplayName = "767 bytes")]
	public void SecretBoxMatchesTweetNaClVectors(string key, string nonce, string message, string box)
	{
		var keyBytes = Convert.FromBase64String(key);
		var nonceBytes = Convert.FromBase64String(nonce);
		var messageBytes = Convert.FromBase64String(message);
		Assert.AreEqual(box, Convert.ToBase64String(Nacl.SecretBox(messageBytes, nonceBytes, keyBytes)));
		CollectionAssert.AreEqual(messageBytes, Nacl.SecretBoxOpen(Convert.FromBase64String(box), nonceBytes, keyBytes));
	}

	[TestMethod]
	public void OpenRejectsAChangedByte()
	{
		var box = Nacl.SecretBox(FirstMessage, FirstNonce, FirstKey);
		for (var i = Nacl.MacBytes; i < box.Length; i++)
			Assert.IsNull(Nacl.SecretBoxOpen(Changed(box, i), FirstNonce, FirstKey), $"Message byte {i - Nacl.MacBytes} was changed.");
	}

	[TestMethod]
	public void OpenRejectsAChangedTag()
	{
		var box = Nacl.SecretBox(FirstMessage, FirstNonce, FirstKey);
		for (var i = 0; i < Nacl.MacBytes; i++)
			Assert.IsNull(Nacl.SecretBoxOpen(Changed(box, i), FirstNonce, FirstKey), $"Tag byte {i} was changed.");
	}

	[TestMethod]
	public void OpenRejectsAWrongKey()
	{
		var box = Nacl.SecretBox(FirstMessage, FirstNonce, FirstKey);
		for (var i = 0; i < Nacl.KeyBytes; i++)
			Assert.IsNull(Nacl.SecretBoxOpen(box, FirstNonce, Changed(FirstKey, i)), $"Key byte {i} was changed.");
	}

	[TestMethod]
	public void OpenRejectsAWrongNonce()
	{
		var box = Nacl.SecretBox(FirstMessage, FirstNonce, FirstKey);
		for (var i = 0; i < Nacl.NonceBytes; i++)
			Assert.IsNull(Nacl.SecretBoxOpen(box, Changed(FirstNonce, i), FirstKey), $"Nonce byte {i} was changed.");
	}

	/// <summary>A box shorter than a tag does not open, nor one with a byte cut off or added.</summary>
	[TestMethod]
	public void OpenRejectsAWrongLength()
	{
		var box = Nacl.SecretBox(FirstMessage, FirstNonce, FirstKey);
		Assert.IsNull(Nacl.SecretBoxOpen(new byte[0], FirstNonce, FirstKey));
		Assert.IsNull(Nacl.SecretBoxOpen(new byte[Nacl.MacBytes - 1], FirstNonce, FirstKey));
		Assert.IsNull(Nacl.SecretBoxOpen(box.Take(box.Length - 1).ToArray(), FirstNonce, FirstKey));
		Assert.IsNull(Nacl.SecretBoxOpen(box.Concat(new byte[1]).ToArray(), FirstNonce, FirstKey));
	}

	/// <summary>Messages from empty to 4000 bytes, ending before, on and after the key stream’s 64-byte blocks, open to what was boxed.</summary>
	[TestMethod]
	[DataRow(0)]
	[DataRow(1)]
	[DataRow(63)]
	[DataRow(64)]
	[DataRow(65)]
	[DataRow(1920)]
	[DataRow(4000)]
	public void OpensWhatWasBoxed(int length)
	{
		var random = new Random(length);
		var key = RandomBytes(random, Nacl.KeyBytes);
		var nonce = RandomBytes(random, Nacl.NonceBytes);
		var message = RandomBytes(random, length);
		var box = Nacl.SecretBox(message, nonce, key);
		Assert.AreEqual(Nacl.MacBytes + length, box.Length);
		CollectionAssert.AreEqual(message, Nacl.SecretBoxOpen(box, nonce, key));
	}

	#endregion

	[TestMethod]
	public void RejectsWrongLengths()
	{
		var key = new byte[Nacl.KeyBytes];
		var nonce = new byte[Nacl.NonceBytes];
		var box = new byte[Nacl.MacBytes];
		Assert.ThrowsExactly<ArgumentException>(() => Nacl.ScalarMult(new byte[Nacl.KeyBytes - 1], key));
		Assert.ThrowsExactly<ArgumentException>(() => Nacl.ScalarMult(key, new byte[Nacl.KeyBytes + 1]));
		Assert.ThrowsExactly<ArgumentException>(() => Nacl.ScalarMultBase(new byte[0]));
		Assert.ThrowsExactly<ArgumentException>(() => Nacl.SecretBox(new byte[1], new byte[Nacl.NonceBytes - 1], key));
		Assert.ThrowsExactly<ArgumentException>(() => Nacl.SecretBox(new byte[1], nonce, new byte[Nacl.KeyBytes + 1]));
		Assert.ThrowsExactly<ArgumentException>(() => Nacl.SecretBoxOpen(box, new byte[Nacl.NonceBytes + 1], key));
		Assert.ThrowsExactly<ArgumentException>(() => Nacl.SecretBoxOpen(box, nonce, new byte[Nacl.KeyBytes - 1]));
	}

	/// <summary>A copy of <paramref name="bytes"/> with the lowest bit of byte <paramref name="index"/> flipped.</summary>
	private static byte[] Changed(byte[] bytes, int index)
	{
		var copy = (byte[])bytes.Clone();
		copy[index] ^= 1;
		return copy;
	}

	private static byte[] RandomBytes(Random random, int length)
	{
		var bytes = new byte[length];
		random.NextBytes(bytes);
		return bytes;
	}

	private static string ToHex(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();

	private static byte[] FromHex(string hex)
	{
		var bytes = new byte[hex.Length / 2];
		for (var i = 0; i < bytes.Length; i++)
			bytes[i] = Convert.ToByte(hex.Substring(2 * i, 2), 16);
		return bytes;
	}
}
