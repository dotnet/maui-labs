// Browser Essentials interop module.
// Loaded by BrowserEssentials.InitializeAsync() via JSHost.ImportAsync and
// bound from C# with [JSImport]. All functions are plain ES module exports
// with no dependencies.

// ---------- Preferences (localStorage) ----------

export function prefGet(key) {
	return globalThis.localStorage.getItem(key);
}

export function prefSet(key, value) {
	globalThis.localStorage.setItem(key, value);
}

export function prefRemove(key) {
	globalThis.localStorage.removeItem(key);
}

export function prefKeys(prefix) {
	const keys = [];
	const storage = globalThis.localStorage;
	for (let i = 0; i < storage.length; i++) {
		const key = storage.key(i);
		if (key !== null && key.startsWith(prefix))
			keys.push(key);
	}
	return keys;
}

// ---------- Base64 helpers ----------

function bytesToBase64(bytes) {
	let binary = '';
	const chunk = 0x8000;
	for (let i = 0; i < bytes.length; i += chunk)
		binary += String.fromCharCode.apply(null, bytes.subarray(i, i + chunk));
	return btoa(binary);
}

function base64ToBytes(base64) {
	const binary = atob(base64);
	const bytes = new Uint8Array(binary.length);
	for (let i = 0; i < binary.length; i++)
		bytes[i] = binary.charCodeAt(i);
	return bytes;
}

// ---------- Clipboard ----------

export function clipboardWriteText(text) {
	return globalThis.navigator.clipboard.writeText(text);
}

export function clipboardReadText() {
	return globalThis.navigator.clipboard.readText();
}

// ---------- Connectivity ----------

export function isOnline() {
	return globalThis.navigator.onLine;
}

export function getConnectionType() {
	const conn = globalThis.navigator.connection;
	return (conn && (conn.type || conn.effectiveType)) || '';
}

export function watchConnectivity(callback) {
	globalThis.addEventListener('online', () => callback(true));
	globalThis.addEventListener('offline', () => callback(false));
	const conn = globalThis.navigator.connection;
	if (conn)
		conn.addEventListener('change', () => callback(globalThis.navigator.onLine));
}

// ---------- Device info ----------

export function getDeviceInfo() {
	const nav = globalThis.navigator;
	const uaData = nav.userAgentData;
	return JSON.stringify({
		userAgent: nav.userAgent || '',
		vendor: nav.vendor || '',
		language: nav.language || '',
		platform: (uaData && uaData.platform) || nav.platform || '',
		mobile: uaData ? !!uaData.mobile : /Mobi|Android|iPhone|iPad/i.test(nav.userAgent || ''),
		brands: (uaData && uaData.brands) ? uaData.brands.map(b => ({ brand: b.brand, version: b.version })) : []
	});
}

// ---------- Display ----------

export function getDisplayInfo() {
	const screen = globalThis.screen;
	const pixelRatio = globalThis.devicePixelRatio || 1;
	return JSON.stringify({
		width: screen.width * pixelRatio,
		height: screen.height * pixelRatio,
		pixelRatio,
		orientation: screen.orientation?.type || (screen.height > screen.width ? 'portrait' : 'landscape'),
		angle: screen.orientation?.angle ?? null
	});
}

export function watchDisplay(callback) {
	globalThis.addEventListener('resize', () => callback());
	if (globalThis.screen.orientation)
		globalThis.screen.orientation.addEventListener('change', () => callback());
}

let wakeLockSentinel = null;
let wakeLockRequested = false;
let wakeLockOperation = null;
let wakeLockRevision = 0;
let watchingWakeLockVisibility = false;

function reconcileWakeLock() {
	// Serialize native operations and recheck intent after each asynchronous step.
	return wakeLockOperation ??= Promise.resolve().then(async () => {
		try {
			while (true) {
				const revision = wakeLockRevision;
				const shouldHold = wakeLockRequested && globalThis.document.visibilityState === 'visible';
				try {
					if (getWakeLock()) {
						if (shouldHold)
							return true;
						await wakeLockSentinel.release();
						wakeLockSentinel = null;
					} else if (shouldHold) {
						wakeLockSentinel = await globalThis.navigator.wakeLock.request('screen');
						if (!getWakeLock() && revision === wakeLockRevision)
							return false;
					} else {
						return !wakeLockRequested;
					}
				} catch {
					// A new visibility or intent may have arrived while the operation failed.
					if (revision === wakeLockRevision)
						return false;
				}
			}
		} finally {
			wakeLockOperation = null;
		}
	});
}

export async function setWakeLock(enabled) {
	if (!globalThis.navigator.wakeLock)
		return !enabled;
	if (!watchingWakeLockVisibility && enabled) {
		globalThis.document.addEventListener('visibilitychange', () => {
			wakeLockRevision++;
			void reconcileWakeLock();
		});
		watchingWakeLockVisibility = true;
	}
	if (wakeLockRequested !== enabled) {
		wakeLockRequested = enabled;
		wakeLockRevision++;
	}
	return reconcileWakeLock();
}

export function getWakeLock() {
	return wakeLockSentinel !== null && !wakeLockSentinel.released;
}

// ---------- App info / theme ----------

export function getAppInfo() {
	return JSON.stringify({
		title: globalThis.document.title || '',
		hostname: globalThis.location.hostname || '',
		url: globalThis.location.href || '',
		rtl: (globalThis.document.dir || globalThis.document.documentElement.dir) === 'rtl'
	});
}

export function prefersDark() {
	return globalThis.matchMedia && globalThis.matchMedia('(prefers-color-scheme: dark)').matches;
}

// ---------- Geolocation ----------

function positionToJson(position) {
	const c = position.coords;
	return JSON.stringify({
		latitude: c.latitude,
		longitude: c.longitude,
		accuracy: c.accuracy,
		altitude: c.altitude,
		altitudeAccuracy: c.altitudeAccuracy,
		heading: c.heading,
		speed: c.speed,
		timestamp: position.timestamp
	});
}

export function geoGetCurrentPosition(enableHighAccuracy, timeoutMs) {
	return new Promise((resolve, reject) => {
		if (!globalThis.navigator.geolocation) {
			reject(new Error('unsupported'));
			return;
		}
		globalThis.navigator.geolocation.getCurrentPosition(
			position => resolve(positionToJson(position)),
			error => reject(new Error(error.code === 1 ? 'permission' : error.message)),
			{ enableHighAccuracy: enableHighAccuracy, timeout: timeoutMs > 0 ? timeoutMs : Infinity, maximumAge: 0 });
	});
}

export function geoWatchStart(enableHighAccuracy, callback, errorCallback) {
	if (!globalThis.navigator.geolocation)
		return -1;
	return globalThis.navigator.geolocation.watchPosition(
		position => callback(positionToJson(position)),
		error => errorCallback(error.code),
		{ enableHighAccuracy: enableHighAccuracy });
}

export function geoWatchStop(watchId) {
	if (globalThis.navigator.geolocation && watchId >= 0)
		globalThis.navigator.geolocation.clearWatch(watchId);
}

// ---------- Battery ----------

function batteryToJson(battery) {
	return JSON.stringify({
		level: battery.level,
		charging: battery.charging,
		chargingTime: battery.chargingTime,
		dischargingTime: battery.dischargingTime
	});
}

export async function batteryStart(callback) {
	if (!globalThis.navigator.getBattery)
		return null;
	const battery = await globalThis.navigator.getBattery();
	const notify = () => callback(batteryToJson(battery));
	battery.addEventListener('levelchange', notify);
	battery.addEventListener('chargingchange', notify);
	return batteryToJson(battery);
}

// ---------- Vibration / haptics ----------

export function vibrationIsSupported() {
	return typeof globalThis.navigator.vibrate === 'function';
}

export function vibrate(durationMs) {
	if (typeof globalThis.navigator.vibrate === 'function')
		globalThis.navigator.vibrate(durationMs);
}

// ---------- Share ----------

export function shareIsSupported() {
	return typeof globalThis.navigator.share === 'function';
}

export function share(title, text, url) {
	const data = {};
	if (title) data.title = title;
	if (text) data.text = text;
	if (url) data.url = url;
	return globalThis.navigator.share(data);
}

export function shareFiles(title, namesJson, typesJson, base64Json) {
	const names = JSON.parse(namesJson);
	const types = JSON.parse(typesJson);
	const contents = JSON.parse(base64Json);
	const files = names.map((name, i) => new File([base64ToBytes(contents[i])], name, { type: types[i] || 'application/octet-stream' }));
	if (!globalThis.navigator.canShare || !globalThis.navigator.canShare({ files }))
		return Promise.reject(new Error('unsupported'));
	const data = { files };
	if (title) data.title = title;
	return globalThis.navigator.share(data);
}

// ---------- Launcher / browser ----------

export function openUrl(url) {
	const destination = new URL(url);
	if (destination.protocol !== 'http:' && destination.protocol !== 'https:')
		return false;

	// With the noopener feature, even a successful open returns null.
	const opened = globalThis.window.open('about:blank', '_blank');
	if (opened === null)
		return false;

	opened.opener = null;
	opened.location.replace(destination.href);
	return true;
}

export function navigateTo(url) {
	// Used for protocol-handler schemes (mailto:, tel:, sms:) — does not unload the app.
	globalThis.location.assign(url);
	return true;
}

export function downloadFileBlob(base64, name) {
	const blob = new Blob([base64ToBytes(base64)], { type: 'application/octet-stream' });
	const url = URL.createObjectURL(blob);
	const link = globalThis.document.createElement('a');
	link.href = url;
	link.download = name;
	try {
		globalThis.document.body.appendChild(link);
		link.click();
	} finally {
		link.remove();
		// Revoking immediately can cancel the browser's download.
		setTimeout(() => URL.revokeObjectURL(url), 60000);
	}
}

// ---------- File picker ----------

export function pickFiles(accept, multiple) {
	return new Promise((resolve, reject) => {
		const input = globalThis.document.createElement('input');
		input.type = 'file';
		if (accept) input.accept = accept;
		input.multiple = !!multiple;
		input.style.display = 'none';
		globalThis.document.body.appendChild(input);
		const done = async files => {
			input.remove();
			try {
				const results = [];
				for (const file of files) {
					const buf = new Uint8Array(await file.arrayBuffer());
					results.push({ name: file.name, type: file.type, size: file.size, dataBase64: bytesToBase64(buf) });
				}
				resolve(JSON.stringify(results));
			} catch (error) {
				reject(error);
			}
		};
		input.addEventListener('change', () => done(Array.from(input.files || [])), { once: true });
		input.addEventListener('cancel', () => done([]), { once: true });
		try {
			if (typeof input.showPicker === 'function')
				input.showPicker();
			else if (globalThis.navigator.userActivation?.isActive === false)
				throw new DOMException('The file picker requires a user gesture.', 'NotAllowedError');
			else
				input.click();
		} catch (error) {
			input.remove();
			reject(error);
		}
	});
}

// ---------- Text to speech ----------

let cancelActiveSpeech;

export function speechGetVoices() {
	const synth = globalThis.speechSynthesis;
	if (!synth)
		return JSON.stringify([]);
	return JSON.stringify(synth.getVoices().map(v => ({ name: v.name, lang: v.lang, isDefault: v.default })));
}

export function speak(text, lang, pitch, rate, volume) {
	return new Promise((resolve, reject) => {
		const synth = globalThis.speechSynthesis;
		if (!synth) {
			reject(new Error('unsupported'));
			return;
		}
		const utterance = new SpeechSynthesisUtterance(text);
		if (lang) utterance.lang = lang;
		if (pitch >= 0) utterance.pitch = pitch;
		if (rate >= 0) utterance.rate = rate;
		if (volume >= 0) utterance.volume = volume;

		function release() {
			if (cancelActiveSpeech !== cancel) return false;
			cancelActiveSpeech = undefined;
			utterance.onend = null;
			utterance.onerror = null;
			return true;
		}

		function cancel() {
			if (!release()) return;
			try {
				// Do not wait for a native event: browsers may not send one on cancellation.
				synth.cancel();
				resolve();
			} catch (error) {
				reject(error);
			}
		}

		cancelActiveSpeech = cancel;
		utterance.onend = () => { if (release()) resolve(); };
		utterance.onerror = e => { if (release()) reject(new Error(e.error)); };
		try {
			synth.speak(utterance);
		} catch (error) {
			if (release()) reject(error);
		}
	});
}

export function speechCancel() {
	cancelActiveSpeech?.();
}

// ---------- Sensors (devicemotion / deviceorientation) ----------

const DEG_TO_RAD = Math.PI / 180;
const GRAVITY = 9.80665;
const sensorRegistrations = new Map();

function orientationToQuaternionJson(e) {
	const x = (e.beta || 0) * DEG_TO_RAD / 2;
	const y = (e.gamma || 0) * DEG_TO_RAD / 2;
	const z = (e.alpha || 0) * DEG_TO_RAD / 2;
	const cX = Math.cos(x), cY = Math.cos(y), cZ = Math.cos(z);
	const sX = Math.sin(x), sY = Math.sin(y), sZ = Math.sin(z);
	return JSON.stringify({
		x: sX * cY * cZ - cX * sY * sZ,
		y: cX * sY * cZ + sX * cY * sZ,
		z: cX * cY * sZ + sX * sY * cZ,
		w: cX * cY * cZ - sX * sY * sZ
	});
}

export function sensorIsSupported(kind) {
	switch (kind) {
		case 'accelerometer':
		case 'gyroscope':
			return 'DeviceMotionEvent' in globalThis;
		case 'orientation':
		case 'compass':
			return 'DeviceOrientationEvent' in globalThis;
		default:
			return false;
	}
}

export async function sensorStart(kind, callback) {
	if (!sensorIsSupported(kind) || sensorRegistrations.has(kind))
		return false;
	let eventName, handler;
	switch (kind) {
		case 'accelerometer':
			eventName = 'devicemotion';
			handler = e => {
				const a = e.accelerationIncludingGravity;
				if (a)
					callback(JSON.stringify({ x: (a.x || 0) / GRAVITY, y: (a.y || 0) / GRAVITY, z: (a.z || 0) / GRAVITY }));
			};
			break;
		case 'gyroscope':
			eventName = 'devicemotion';
			handler = e => {
				const r = e.rotationRate;
				if (r)
					callback(JSON.stringify({ x: (r.beta || 0) * DEG_TO_RAD, y: (r.gamma || 0) * DEG_TO_RAD, z: (r.alpha || 0) * DEG_TO_RAD }));
			};
			break;
		case 'orientation':
			eventName = 'deviceorientation';
			handler = e => callback(orientationToQuaternionJson(e));
			break;
		case 'compass':
			eventName = 'ondeviceorientationabsolute' in globalThis ? 'deviceorientationabsolute' : 'deviceorientation';
			handler = e => {
				// webkitCompassHeading is iOS Safari; otherwise derive from absolute alpha.
				const heading = typeof e.webkitCompassHeading === 'number'
					? e.webkitCompassHeading
					: (e.absolute && e.alpha !== null ? (360 - e.alpha) % 360 : null);
				if (heading !== null)
					callback(JSON.stringify({ heading: heading }));
			};
			break;
	}
	const registration = { eventName, handler, listening: false };
	sensorRegistrations.set(kind, registration);
	try {
		// iOS Safari requires an explicit permission request.
		const eventCtor = kind === 'accelerometer' || kind === 'gyroscope'
			? globalThis.DeviceMotionEvent : globalThis.DeviceOrientationEvent;
		if (typeof eventCtor.requestPermission === 'function' && await eventCtor.requestPermission() !== 'granted')
			return false;
		if (sensorRegistrations.get(kind) !== registration)
			return false;
		globalThis.addEventListener(eventName, handler);
		registration.listening = true;
		return true;
	} catch {
		return false;
	} finally {
		if (!registration.listening && sensorRegistrations.get(kind) === registration)
			sensorRegistrations.delete(kind);
	}
}

export function sensorStop(kind) {
	const registration = sensorRegistrations.get(kind);
	sensorRegistrations.delete(kind);
	if (registration?.listening)
		globalThis.removeEventListener(registration.eventName, registration.handler);
}

// ---------- App package files (fetch relative to base URL) ----------

export async function fetchAppFile(path) {
	const response = await globalThis.fetch(new URL(path, globalThis.document.baseURI), { method: 'GET' });
	if (!response.ok)
		return null;
	return bytesToBase64(new Uint8Array(await response.arrayBuffer()));
}

export async function appFileExists(path) {
	try {
		const response = await globalThis.fetch(new URL(path, globalThis.document.baseURI), { method: 'HEAD' });
		return response.ok;
	} catch {
		return false;
	}
}

// ---------- Screen reader announcements (aria-live) ----------

let ariaLiveRegion = null;

export function announce(text) {
	const doc = globalThis.document;
	if (!ariaLiveRegion) {
		ariaLiveRegion = doc.createElement('div');
		ariaLiveRegion.setAttribute('aria-live', 'polite');
		ariaLiveRegion.setAttribute('role', 'status');
		ariaLiveRegion.style.cssText = 'position:absolute;width:1px;height:1px;margin:-1px;padding:0;overflow:hidden;clip:rect(0 0 0 0);white-space:nowrap;border:0;';
		doc.body.appendChild(ariaLiveRegion);
	}
	// Clear then set so repeated identical announcements are re-read.
	ariaLiveRegion.textContent = '';
	globalThis.setTimeout(() => { ariaLiveRegion.textContent = text; }, 50);
}
