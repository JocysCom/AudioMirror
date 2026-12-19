// Audio Mirror’s encrypted link to the PC: agrees on keys that only this device and the PC know (ListenerSession.cs does the
// PC’s half), then opens and seals every message with them. This device has a key pair of its own, made here, whose private
// key never leaves this browser. The PC learns its public key once, when this device proves it has the one-time code from the
// QR code, or the access key typed here; from then on this device proves that it holds its own private key. The PC’s key is
// checked against the fingerprint from the QR code. tweetnacl-js does the cryptography, as browsers offer theirs only to
// HTTPS pages.
'use strict';
window.audioMirrorLink = (function () {
	// The version of the messages, and their types: ListenerSession.cs has the same numbers.
	var VERSION = 3;
	var CLIENT_HELLO = 1, SERVER_HELLO = 2, CLIENT_PROOF = 3, SERVER_PROOF = 4, SEALED = 5, REFUSED = 6;
	// How this device proves itself: with its own key, with the QR code’s one-time code, or with the access key (ListenerProof in
	// ListenerAccess.cs).
	var OWN_KEY = 0, ONE_TIME_CODE = 1, ACCESS_KEY = 2;
	var LABEL = 'AudioMirror ' + VERSION;
	// Characters that group a key for reading and do not count, as on the PC.
	var SEPARATORS = ' \t\u00a0-';

	var store = window.localStorage;
	// What will make this device known to the PC: { proof, secret, fingerprint }. Null once it has, and never stored.
	var pass = null;
	var socket = null;

	// The key as the PC uses it (ListenerKeys.Normalize), so it works however it was typed: spaces and dashes left out, small
	// letters a to z as capitals, O as 0, I or L as 1, and every other character as it is, composed as keyboards type accents.
	function normalize(key) {
		var text = '';
		key = key.normalize('NFC');
		for (var i = 0; i < key.length; i++) {
			var c = key.charAt(i);
			if (SEPARATORS.indexOf(c) >= 0) continue;
			if (c >= 'a' && c <= 'z') c = c.toUpperCase();
			if (c === 'O') c = '0';
			else if (c === 'I' || c === 'L') c = '1';
			text += c;
		}
		return text;
	}

	// The QR code’s address carries the one-time code and the PC’s fingerprint after the #, which browsers never send. They are
	// taken off the address, so they are not left in the history or a shared link.
	function takePassFromAddress() {
		var code = /[#&]c=([\w-]+)/.exec(location.hash), fingerprint = /[#&]f=([\w-]+)/.exec(location.hash);
		if (location.hash) history.replaceState(null, '', location.pathname);
		if (code && fingerprint) pass = { proof: ONE_TIME_CODE, secret: code[1], fingerprint: fingerprint[1] };
	}

	// This browser’s own random bytes, kept under a name: made on first use.
	function kept(name, length) {
		var text = store.getItem(name) || '';
		if (text.length !== length * 2 || !/^[0-9a-f]+$/.test(text)) {
			text = toHex(nacl.randomBytes(length));
			store.setItem(name, text);
		}
		return fromHex(text);
	}

	function toHex(bytes) {
		var text = '';
		for (var i = 0; i < bytes.length; i++) text += (bytes[i] < 16 ? '0' : '') + bytes[i].toString(16);
		return text;
	}

	function fromHex(text) {
		var bytes = new Uint8Array(text.length / 2);
		for (var i = 0; i < bytes.length; i++) bytes[i] = parseInt(text.substr(i * 2, 2), 16);
		return bytes;
	}

	function utf8(text) {
		return new TextEncoder().encode(text);
	}

	function concat() {
		var total = 0, offset = 0, i;
		for (i = 0; i < arguments.length; i++) total += arguments[i].length;
		var result = new Uint8Array(total);
		for (i = 0; i < arguments.length; i++) {
			result.set(arguments[i], offset);
			offset += arguments[i].length;
		}
		return result;
	}

	function base64Url(bytes) {
		var text = '';
		for (var i = 0; i < bytes.length; i++) text += String.fromCharCode(bytes[i]);
		return btoa(text).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
	}

	function equal(a, b) {
		if (a.length !== b.length) return false;
		var difference = 0;
		for (var i = 0; i < a.length; i++) difference |= a[i] ^ b[i];
		return difference === 0;
	}

	// HMAC-SHA512 (RFC 2104) on tweetnacl’s SHA-512, whose block is 128 bytes.
	function hmacSha512(key, data) {
		var block = 128;
		if (key.length > block) key = nacl.hash(key);
		var padded = new Uint8Array(block);
		padded.set(key);
		var inner = new Uint8Array(block + data.length);
		var outer = new Uint8Array(block + 64);
		for (var i = 0; i < block; i++) {
			inner[i] = padded[i] ^ 0x36;
			outer[i] = padded[i] ^ 0x5c;
		}
		inner.set(data, block);
		outer.set(nacl.hash(inner), block);
		return nacl.hash(outer);
	}

	// A message’s nonce: its number in its direction, little-endian. Each direction has its own key.
	function nonce(counter) {
		var bytes = new Uint8Array(24);
		for (var i = 0; i < 8; i++) {
			bytes[i] = counter % 256;
			counter = Math.floor(counter / 256);
		}
		return bytes;
	}

	function close() {
		if (!socket) return;
		socket.onmessage = socket.onclose = null;
		socket.close();
		socket = null;
	}

	// Connects, and calls one or more of the handlers:
	//   ready()         the PC let this device in, and proved itself: messages follow;
	//   message(plain)  an opened message;
	//   known()         the PC knows this device from now on: the link is closed, to be opened again to listen;
	//   failed(reason)  the link is closed, and trying again as it is would not help: 'version', 'other', 'code', 'key',
	//                   'paused', 'forgotten' or 'broken';
	//   closed()        the PC was not reached, or the connection ended.
	function open(handlers) {
		close();
		var current = pass || { proof: OWN_KEY, secret: '', fingerprint: store.getItem('am.fingerprint') };
		var id = kept('am.id', 16), own = nacl.box.keyPair.fromSecretKey(kept('am.own', 32)), fresh = nacl.box.keyPair();
		var state = 'hello', up = 0, down = 0, sendKey, receiveKey, pcProof, fingerprint;

		function fail(reason) {
			close();
			pass = null;
			handlers.failed(reason);
		}

		function greeted(message) {
			if (message[0] === SERVER_HELLO && message[1] !== VERSION) return fail('version');
			if (message.length !== 66 || message[0] !== SERVER_HELLO) return fail('other');
			var pcOwn = message.subarray(2, 34), pcFresh = message.subarray(34, 66);
			fingerprint = base64Url(nacl.hash(pcOwn).subarray(0, 16));
			// No proof goes to another PC. Only a key typed here comes without a fingerprint: it trusts the PC that knows the key.
			if (current.fingerprint ? current.fingerprint !== fingerprint : current.proof !== ACCESS_KEY) return fail('other');
			var secret = hmacSha512(utf8(current.secret), concat(utf8(LABEL), [current.proof], id, own.publicKey, fresh.publicKey,
				pcOwn, pcFresh, nacl.scalarMult(fresh.secretKey, pcFresh), nacl.scalarMult(fresh.secretKey, pcOwn),
				nacl.scalarMult(own.secretKey, pcFresh)));
			var keys = hmacSha512(secret, [1]), proofs = hmacSha512(secret, [2]);
			receiveKey = keys.subarray(0, 32);
			sendKey = keys.subarray(32, 64);
			pcProof = proofs.subarray(32, 64);
			state = 'proof';
			socket.send(concat([CLIENT_PROOF], proofs.subarray(0, 32)));
		}

		function answered(message) {
			if (message[0] === REFUSED) {
				if (current.proof === OWN_KEY) store.removeItem('am.known');
				return fail(message[1] ? 'paused' : ['forgotten', 'code', 'key'][current.proof]);
			}
			if (message.length !== 33 || message[0] !== SERVER_PROOF || !equal(message.subarray(1), pcProof)) return fail('other');
			if (current.proof !== OWN_KEY) {
				store.setItem('am.fingerprint', fingerprint);
				store.setItem('am.known', '1');
				pass = null;
				close();
				return handlers.known();
			}
			state = 'ready';
			handlers.ready();
		}

		socket = new WebSocket((location.protocol === 'https:' ? 'wss://' : 'ws://') + location.host + '/ws');
		socket.binaryType = 'arraybuffer';
		socket.onopen = function () {
			socket.send(concat([CLIENT_HELLO, VERSION, current.proof], id, own.publicKey, fresh.publicKey));
		};
		socket.onmessage = function (event) {
			var message = new Uint8Array(event.data);
			if (state === 'hello') return greeted(message);
			if (state === 'proof') return answered(message);
			if (message[0] !== SEALED) return;
			var plain = nacl.secretbox.open(message.subarray(1), nonce(down++), receiveKey);
			if (!plain) return fail('broken');
			handlers.message(plain);
		};
		socket.onclose = function () {
			close();
			handlers.closed();
		};
		// Sends a message over this link.
		send = function (plain) {
			if (state === 'ready' && socket) socket.send(concat([SEALED], nacl.secretbox(plain, nonce(up++), sendKey)));
		};
	}
	var send = function () { };

	takePassFromAddress();
	// Scanned again into the open page, only the part after the # changes, and the page would not notice.
	window.addEventListener('hashchange', function () { location.reload(); });
	// What versions before one-time codes kept: the access key.
	store.removeItem('am.key');

	return {
		open: open,
		close: close,
		send: function (plain) { send(plain); },
		normalize: normalize,
		// Whether there is a code or a key to make this device known with.
		hasPass: function () { return !!pass; },
		useKey: function (key) { pass = { proof: ACCESS_KEY, secret: normalize(key), fingerprint: null }; },
		isKnown: function () { return !!store.getItem('am.known'); }
	};
})();
