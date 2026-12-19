// Audio Mirror’s player: plays the sound a PC sends over the local network, over the encrypted link that link.js opens.
'use strict';
(function () {
	// What a message holds, as in ListenerSession.cs. The PC’s answer to a status message needs no name here: any message shows that
	// the PC is there.
	var AUDIO = 0x10, CONFIG = 0x11, STATUS = 0x20, START_FLAG = 1;
	// A sound packet’s bytes before its samples: the type, the flags and the place of its first frame in the sound.
	var AUDIO_HEAD = 6;
	// The fewest characters a key has, as on the PC (ListenerKeys.ShortestKey).
	var SHORTEST_KEY = 8;
	// Why the PC did not let this device in, or the link ended, for each reason link.js gives; the last ones ask for a new QR code or key.
	var NEEDS_PASS = 'Scan the QR\u00a0code on the PC\u2019s \u2018Devices\u2019 tab, or type the key.';
	var FAILURES = {
		version: 'Audio Mirror on the PC is another version now: reload this page.',
		broken: 'The sound did not decrypt: tap \u2018Listen\u2019 to connect again.',
		other: 'This is not the PC this browser knew, or Audio Mirror on it was set up again. ' + NEEDS_PASS,
		code: 'That QR\u00a0code was used already or is too old: scan the one the PC shows now.',
		key: 'The PC did not accept the key.',
		paused: 'Too many wrong keys were typed: the PC takes none for up to an hour. Scan the QR\u00a0code on its \u2018Devices\u2019 tab instead.',
		forgotten: 'The PC does not know this device any more. ' + NEEDS_PASS
	};

	// Sound kept ahead of playing, in seconds: it rides out Wi-Fi hiccups. The PC can add a delay on top: to line this device up,
	// or to ride out longer hiccups. A cushion anywhere between the least and the most is left as it is, so the sound stays where
	// it was.
	var CUSHION = 0.1, LEAST_CUSHION = 0.02, MOST_CUSHION = 0.3;
	// The least time ahead a packet can still start in time, and how long packets may all come too late before playing starts afresh.
	var LEAST_AHEAD = 0.005, MOST_LATE = 0.5;
	// How long the packets show where the sound belongs before it moves there: the first chirp of a lag measurement comes after a
	// second. Later it moves only when it is more than MOST_BEHIND late, an echo beside the other devices, or, in silence, more
	// than LEAST_MOVE out of place.
	var SETTLE = 0.8, MOST_BEHIND = 0.04, LEAST_MOVE = 0.01;
	// Playing speeds up or slows down by at most 0.2 %, which nobody hears, to keep the cushion as it is: the PC’s clock and
	// this device’s run at slightly different speeds.
	var MOST_SPEED = 0.002, SPEED_GAIN = 0.2;
	var RETRY_SECONDS = [1, 2, 5, 10];
	// The status messages, one a second, that the PC may leave unanswered before it counts as gone: a PC that goes to sleep, or
	// loses its network, does not end the connection, and this device would only notice after many minutes.
	var MOST_UNANSWERED = 5;
	// How often the page checks that the device still counts it as a media player and keeps the screen on.
	var AWAKE_SECONDS = 5;
	// The silent videos: WebM first, which browsers decode themselves, then MP4, which iPhones need, but some phones’ decoders
	// get stuck on.
	var AWAKE_VIDEOS = {
		'awake.webm': 'video/webm; codecs="vp8, opus"',
		'awake.mp4': 'video/mp4; codecs="avc1.42E01E, mp4a.40.2"'
	};
	// When neither the Wake Lock nor the silent video keeps the screen on.
	var SLEEP_HINT = 'This browser lets the screen go off. The sound should play on; if it stops, set a longer screen timeout on '
		+ 'this device.';

	var link = window.audioMirrorLink;
	var listenButton = document.getElementById('listenButton');
	var stateText = document.getElementById('state');
	var detailsText = document.getElementById('details');
	var keyForm = document.getElementById('keyForm');
	var keyInput = document.getElementById('keyInput');
	var eyeButton = document.getElementById('eyeButton');
	var eyeSlash = document.getElementById('eyeSlash');
	var listenRow = document.getElementById('listenRow');
	var changeKeyButton = document.getElementById('changeKeyButton');
	var hintText = document.getElementById('hint');
	var awakeVideo = document.getElementById('awakeVideo');
	var silentAudio = new Audio(silentSound());
	silentAudio.loop = true;
	var awakeHint = hintText.textContent;
	var keyFormOpen = false;

	var listening = false, context = null;
	// What keeps the screen on, the silent videos loaded, and where the video was when last checked.
	var wakeLock = null, awakeVideos = [], awakeTimer = null, awakeTime = null;
	// The timer of the status messages runs while the PC lets this device in.
	var retries = 0, retryTimer = null, statusTimer = null, unanswered = 0;
	// What the PC’s settings say; its delay in seconds here.
	var sampleRate = 48000, delay = 0, enabled = false;

	// The sound’s timing, in seconds of the browser’s audio clock, context.currentTime, by which sounds are scheduled.
	// When the next packet plays; 0 to start afresh with it.
	var next = 0;
	// The place in the PC’s sound where the next packet begins, if none is lost.
	var expectedPlace = 0;
	// Until when sound is scheduled already.
	var playedUntil = 0;
	// How long before its time a packet came, at the least since the last status message.
	var leastLead = Infinity;
	// Since when every packet has come too late; null while they come in time.
	var lateSince = null;
	// When the sound moves to where it belongs, by the steady clock; 0 once it has.
	var settleAt = 0;
	// How much sound has come since it started, in seconds.
	var came = 0;
	// How far three things run ahead of this device’s steady clock, performance.now(), each the most of late (RecentMost): the sound
	// that comes, the clock it is scheduled by, and the output’s own clock.
	var quickest, soundClock, outputClock;
	// How long sound stays here, from when the quickest packets come until the output plays them, without the PC’s delay; 0 while
	// unknown. Kept for the next visits: the lag measured on the PC holds only while this stays the same.
	var stay = Number(localStorage.getItem('am.stay'));
	var dropouts = 0;

	function setState(text) {
		stateText.textContent = text;
	}

	function showButton() {
		listenButton.textContent = listening ? 'Stop' : 'Listen';
		listenButton.className = listening ? 'stop' : '';
	}

	// The typed key shows as dots, as a password does, until the eye shows it; the eye is crossed out while it does.
	function showKey(shown) {
		keyInput.type = shown ? 'text' : 'password';
		eyeButton.setAttribute('aria-pressed', shown ? 'true' : 'false');
		eyeButton.title = shown ? 'Hide the key' : 'Show the key';
		eyeSlash.setAttribute('class', shown ? '' : 'hidden');
	}

	// The key form or the Listen button, one at a time, so it is clear which button listens. Below either, a way to type
	// another key, or to cancel: only while the PC still knows this device.
	function showKeyForm(shown, cancellable) {
		keyFormOpen = shown;
		keyForm.className = shown ? '' : 'hidden';
		listenRow.className = shown ? 'hidden' : '';
		changeKeyButton.textContent = shown ? 'Cancel' : 'Type another key';
		changeKeyButton.className = (shown ? cancellable : link.isKnown()) ? 'small' : 'small hidden';
		if (!shown) showKey(false);
	}

	function listen() {
		if (listening) return;
		if (!link.isKnown() && !link.hasPass()) {
			showKeyForm(true, false);
			keyInput.focus();
			setState(NEEDS_PASS);
			return;
		}
		listening = true;
		retries = 0;
		// Stops this browser’s other tabs, below.
		localStorage.setItem('am.listening', String(Date.now()));
		// Made for the headphones or speaker in use now. Steady rather than quick: the PC lines up what plays later.
		context = new (window.AudioContext || window.webkitAudioContext)({ latencyHint: 'playback' });
		// Never quite silent, at a level far below hearing: after half a minute of silence Chrome and Edge stop the output, and the
		// next sound then starts up to 60 ms out of its place.
		if (context.createConstantSource) {
			var trace = context.createConstantSource();
			trace.offset.value = 1e-7;
			trace.connect(context.destination);
			trace.start();
		}
		next = playedUntil = 0;
		// On iPhones, plays even with the side switch set to silent.
		try { if (navigator.audioSession) navigator.audioSession.type = 'playback'; } catch (e) { }
		stayAwake();
		awakeTimer = setInterval(checkAwake, AWAKE_SECONDS * 1000);
		connect();
		showButton();
	}

	function stop(text) {
		if (!listening) return;
		listening = false;
		clearTimeout(retryTimer);
		clearInterval(awakeTimer);
		closeLink();
		context.close();
		if (wakeLock) { wakeLock.release(); wakeLock = null; }
		awakeVideo.pause();
		silentAudio.pause();
		setState(text || 'Stopped.');
		detailsText.textContent = '';
		showButton();
	}

	// Keeps the device playing. The silent sound makes the page a media player to the device, which phones let play on with the
	// screen off or another app in front: they disconnect any other page after a few minutes, and do not count the sound this
	// script plays. The screen stays on as well while the page is in front, for browsers that stop the page all the same. Called
	// when Listen is tapped, as phones let a page start to play only then, when the page comes to the front, and every few
	// seconds while it is there, as another app’s sound, a low battery or a failed decoder can end any of them.
	function stayAwake() {
		context.resume();
		if (silentAudio.paused) start(silentAudio);
		if (wakeLock || document.visibilityState !== 'visible') return;
		// Browsers offer the Wake Lock only to HTTPS pages. Elsewhere, or when it is refused, the silent video plays: browsers keep
		// the screen on for a playing video with sound.
		if (navigator.wakeLock) navigator.wakeLock.request('screen').then(keepLock, playAwakeVideo);
		else playAwakeVideo();
	}

	function keepLock(lock) {
		// Stopped meanwhile, or another request was answered first.
		if (!listening || wakeLock) {
			lock.release();
			return;
		}
		wakeLock = lock;
		lock.addEventListener('release', function () { if (wakeLock === lock) wakeLock = null; });
		awakeVideo.pause();
	}

	// Plays the silent video: the next one when there is none yet, or when this one failed or stands still.
	function playAwakeVideo() {
		if (!listening || awakeVideos.length === 0) return;
		if (!awakeVideo.src || awakeVideo.error || awakeVideo.currentTime === awakeTime) {
			awakeVideos.push(awakeVideos.shift());
			awakeVideo.src = awakeVideos[awakeVideos.length - 1];
		}
		if (awakeVideo.paused) start(awakeVideo);
	}

	// Says whether the screen is kept on, by what played since the last check, and starts again what stopped.
	function checkAwake() {
		if (document.visibilityState !== 'visible') return;
		var kept = wakeLock || !awakeVideo.paused && !awakeVideo.error && awakeVideo.currentTime !== awakeTime;
		hintText.textContent = kept ? awakeHint : SLEEP_HINT;
		stayAwake();
		awakeTime = awakeVideo.currentTime;
	}

	// Plays a sound or video. Refused, it stays paused, and the next check tries again.
	function start(media) {
		var playing = media.play();
		if (playing) playing.catch(function () { });
	}

	// Silence as a sound file, made here. Twenty seconds of it, played again and again: only sound longer than five seconds makes
	// a page a media player in Chrome.
	function silentSound() {
		var rate = 8000, length = 20 * rate, head = 44;
		var bytes = new Uint8Array(head + length), view = new DataView(bytes.buffer);
		function write(at, text) {
			for (var i = 0; i < text.length; i++) bytes[at + i] = text.charCodeAt(i);
		}
		write(0, 'RIFF');
		view.setUint32(4, head - 8 + length, true);
		write(8, 'WAVEfmt ');
		// The format: its size, PCM, one channel, frames and bytes per second, and 1 byte, or 8 bits, per frame.
		view.setUint32(16, 16, true);
		view.setUint16(20, 1, true);
		view.setUint16(22, 1, true);
		view.setUint32(24, rate, true);
		view.setUint32(28, rate, true);
		view.setUint16(32, 1, true);
		view.setUint16(34, 8, true);
		write(36, 'data');
		view.setUint32(40, length, true);
		// The middle of the range of 8-bit samples.
		bytes.fill(128, head);
		return URL.createObjectURL(new Blob([bytes], { type: 'audio/wav' }));
	}

	// The device’s media controls, as on its lock screen and its headphones, do what the page’s button does.
	function setMediaControls() {
		var media = navigator.mediaSession;
		if (!media) return;
		media.setActionHandler('play', listen);
		media.setActionHandler('pause', function () { stop(); });
		// Not known to every browser.
		try { media.setActionHandler('stop', function () { stop(); }); } catch (e) { }
	}

	function closeLink() {
		clearInterval(statusTimer);
		link.close();
	}

	// Connects to listen. With a QR code’s or typed key’s pass the PC first gets to know this device: that also happens without
	// listening, as soon as the page opens, so the code works whenever Listen is tapped.
	function connect() {
		closeLink();
		clearTimeout(retryTimer);
		setState('Connecting\u2026');
		link.open({
			ready: function () {
				retries = unanswered = 0;
				setState('Connected.');
				statusTimer = setInterval(sendStatus, 1000);
			},
			message: receive,
			known: function () {
				showKeyForm(false);
				if (listening) connect();
				else setState('This device is ready: tap \u2018Listen\u2019.');
			},
			failed: function (reason) {
				stop();
				setState(FAILURES[reason]);
				if (reason !== 'version' && reason !== 'broken' && !(reason === 'code' && link.isKnown())) showKeyForm(true, link.isKnown());
			},
			closed: retry
		});
	}

	// The PC was not reached, or is gone: tries again in a while.
	function retry() {
		closeLink();
		var seconds = RETRY_SECONDS[Math.min(retries++, RETRY_SECONDS.length - 1)];
		setState('Not connected to the PC: trying again in ' + seconds + '\u00a0s. Is this device on the same network?');
		retryTimer = setTimeout(connect, seconds * 1000);
	}

	function receive(plain) {
		unanswered = 0;
		if (plain[0] === CONFIG) {
			sampleRate = (plain[1] | plain[2] << 8 | plain[3] << 16 | plain[4] << 24) >>> 0;
			delay = (plain[5] | plain[6] << 8) / 1000;
			enabled = plain[7] === 1;
			next = 0;
			setState(enabled ? 'Playing the PC\u2019s sound.' : 'Paused on the PC: this device\u2019s status there is \u2018Disabled\u2019.');
		} else if (plain[0] === AUDIO && enabled) {
			play(plain);
		}
	}

	// Plays one packet at its own place in the sound. The places do not move for a hiccup: what comes too late is left out, and the
	// sound after it is still in time with the other devices.
	function play(packet) {
		if (packet.length <= AUDIO_HEAD) return;
		// The browser has not let the sound start yet, or holds it, as during a call: it starts afresh after that.
		if (context.state !== 'running') {
			next = 0;
			return;
		}
		var view = new DataView(packet.buffer, packet.byteOffset, packet.length);
		var frames = (packet.length - AUDIO_HEAD) / 4, length = frames / sampleRate, place = view.getUint32(2, true);
		var now = context.currentTime, steady = performance.now() / 1000;
		if ((packet[1] & START_FLAG) || next === 0) {
			startAfresh(steady);
		} else {
			// Sound the PC left out, as when the network stood still for long, passes in silence.
			var missing = ((place - expectedPlace) >>> 0) / sampleRate;
			next += missing;
			came += missing;
		}
		expectedPlace = (place + frames) >>> 0;

		// The device takes its sound in portions, so the clock the sound is scheduled by jumps, and gets ahead of the output by
		// now more, now less. The output’s own clock runs evenly: the sound keeps its place by that one.
		var sound = soundClock.add(now - steady, steady), output = outputClock.add(outputAhead(), steady);
		var settled = settleAt !== 0 && steady >= settleAt, cushion = output + stay - sound;
		if (output !== -Infinity && (settled || !settleAt) && (cushion < LEAST_CUSHION || cushion > MOST_CUSHION)) {
			stay = sound - output + CUSHION;
			localStorage.setItem('am.stay', stay);
			cushion = CUSHION;
			settled = true;
		}
		// Until then, and in browsers that do not tell their output’s clock, the sound keeps to the clock it is scheduled by.
		if (output === -Infinity || !stay) cushion = CUSHION;
		var belongs = came - quickest.add(came - steady, steady) + sound + Math.max(cushion, LEAST_CUSHION) + delay;
		if (next === 0) next = belongs;

		var lead = next - now;
		leastLead = Math.min(leastLead, lead);
		if (lead >= LEAST_AHEAD) {
			lateSince = null;
		} else if (lateSince === null) {
			lateSince = now;
			dropouts++;
		} else if (now - lateSince > MOST_LATE) {
			// Late for so long, it is no hiccup: the network has become slower. The next packet starts afresh.
			next = 0;
			return;
		}

		var behind = next - belongs, silent = isSilent(view);
		// This device stood still for a moment, and everything after it plays later.
		var stoodStill = !settleAt && behind > MOST_BEHIND;
		if (stoodStill) dropouts++;
		// Nobody hears silence get shorter or longer, so the sound moves into its place there.
		if (settled || stoodStill || !settleAt && silent && Math.abs(behind) > LEAST_MOVE) {
			settleAt = 0;
			next = belongs;
			behind = 0;
		}
		var speed = 1 + Math.max(-MOST_SPEED, Math.min(MOST_SPEED, SPEED_GAIN * behind));
		// What is too late, or where earlier sound still plays, is left out.
		var from = Math.max(next, playedUntil, now + LEAST_AHEAD), until = next + length / speed;
		if (!silent && from < until) {
			var buffer = context.createBuffer(2, frames, sampleRate);
			var left = buffer.getChannelData(0), right = buffer.getChannelData(1);
			for (var i = 0; i < frames; i++) {
				left[i] = view.getInt16(AUDIO_HEAD + i * 4, true) / 32768;
				right[i] = view.getInt16(AUDIO_HEAD + i * 4 + 2, true) / 32768;
			}
			var source = context.createBufferSource();
			source.buffer = buffer;
			source.playbackRate.value = speed;
			source.connect(context.destination);
			source.start(from, (from - next) * speed);
			playedUntil = until;
		}
		next = until;
		came += length;
	}

	// The sound starts again here: the first packet may have come late, so those after it show where the sound belongs.
	function startAfresh(steady) {
		next = came = 0;
		lateSince = null;
		settleAt = steady + SETTLE;
		quickest = new RecentMost(10);
		soundClock = new RecentMost(0.5);
		outputClock = new RecentMost(0.5);
	}

	// The most a value has been within the last one to two spans of so many seconds.
	function RecentMost(span) {
		var most = -Infinity, before = -Infinity, since = 0;
		this.add = function (value, time) {
			if (time - since > span) {
				before = most;
				most = -Infinity;
				since = time;
			}
			most = Math.max(most, value);
			return Math.max(most, before);
		};
	}

	// How far the output’s clock is ahead of the steady one, by the output’s latest time stamp; -Infinity while it has none.
	function outputAhead() {
		var stamp = context.getOutputTimestamp ? context.getOutputTimestamp() : {};
		return stamp.contextTime > 0 ? stamp.contextTime - stamp.performanceTime / 1000 : -Infinity;
	}

	function isSilent(view) {
		for (var i = AUDIO_HEAD; i < view.byteLength; i += 4) {
			if (view.getUint32(i, true) !== 0) return false;
		}
		return true;
	}

	// Tells the PC every second how much sound waits to play, the dropouts, whether the page plays, and the delay that would have
	// been just enough for every packet since the last report to come in time.
	function sendStatus() {
		if (++unanswered > MOST_UNANSWERED) {
			retry();
			return;
		}
		var buffered = Math.max(0, Math.min(65535, Math.round((next - context.currentTime) * 1000)));
		// Whether the page’s sound runs at all: the PC knows itself whether it lets this device play.
		var playing = context.state === 'running' ? 1 : 0;
		// Below 0 when less than the cushion would do, and as low as it goes when nothing came (HiccupMeter.NothingCame).
		var needed = Math.max(-32768, Math.min(32767, Math.ceil((delay + LEAST_AHEAD - leastLead) * 1000)));
		leastLead = Infinity;
		link.send(new Uint8Array([STATUS, buffered & 255, buffered >> 8,
			dropouts & 255, (dropouts >> 8) & 255, (dropouts >> 16) & 255, (dropouts >>> 24) & 255, playing,
			needed & 255, (needed >> 8) & 255]));
		detailsText.textContent = enabled ? 'Buffer ' + buffered + '\u00a0ms. Dropouts ' + dropouts + '.' : '';
	}

	listenButton.addEventListener('click', function () {
		if (listening) stop();
		else listen();
	});

	document.getElementById('keyButton').addEventListener('click', function () {
		var key = keyInput.value;
		if (link.normalize(key).length < SHORTEST_KEY) {
			setState('That key is too short: a key has at least ' + SHORTEST_KEY + ' characters.');
			return;
		}
		link.useKey(key);
		keyInput.value = '';
		showKeyForm(false);
		if (listening) connect();
		else listen();
	});

	// Opens the key form, or closes it again.
	changeKeyButton.addEventListener('click', function () {
		if (keyFormOpen) {
			keyInput.value = '';
			showKeyForm(false);
			return;
		}
		showKeyForm(true, true);
		keyInput.focus();
	});

	// Pressing the eye leaves the typing in the field, so a phone’s keyboard stays open.
	eyeButton.addEventListener('mousedown', function (event) {
		event.preventDefault();
	});

	eyeButton.addEventListener('click', function () {
		showKey(keyInput.type === 'password');
	});

	// The browser’s tabs are one listener to the PC, which keeps only its latest connection: a tab that starts listening stops
	// the others, or they would take the connection from each other again and again.
	window.addEventListener('storage', function (event) {
		if (event.key === 'am.listening' && listening) stop('Listening in another tab of this browser.');
	});

	document.addEventListener('visibilitychange', function () {
		if (document.visibilityState === 'visible' && listening) stayAwake();
	});

	// The silent videos this browser may play, loaded now so that Listen can start one at once: phones let a page start playing
	// only when it is tapped. As blobs, so the browser needs no byte ranges from the PC, as iPhones do for a video file.
	Promise.all(Object.keys(AWAKE_VIDEOS).filter(function (name) {
		return awakeVideo.canPlayType(AWAKE_VIDEOS[name]);
	}).map(function (name) {
		return fetch(name).then(function (response) { return response.blob(); });
	})).then(function (blobs) {
		awakeVideos = blobs.map(function (blob) { return URL.createObjectURL(blob); });
	}, function () { });
	setMediaControls();

	if (link.hasPass() || link.isKnown()) {
		showKeyForm(false);
		if (link.hasPass()) connect();
	} else {
		showKeyForm(true, false);
		setState('This device is new to the PC.');
	}
})();
