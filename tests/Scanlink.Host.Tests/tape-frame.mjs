const tracePath = process.argv[2];
const trace = await import(pathToFile(tracePath));
const buffers = [];

const draws = [];
const blitMismatches = [];
const ctx = new Proxy({
    measureText: () => ({ width: 0 }),
    drawImage(_image, _sx, _sy, sw, sh, _dx, _dy, dw, dh) {
        draws.push(_sx);
        if (sw !== undefined && dw !== undefined && sw !== dw)
            blitMismatches.push({ sw, dw, sh, dh });
    },
}, {
    get(target, prop) {
        if (prop in target)
            return target[prop];
        if (prop === "canvas")
            return { width: 800, height: 40 };
        return () => {};
    },
    set(target, prop, value) {
        target[prop] = value;
        return true;
    },
});

function makeCanvas() {
    return {
        width: 10,
        height: 10,
        style: {},
        parentElement: { clientWidth: 200 },
        getContext: () => ctx,
    };
}

function stageCanvas(stageH) {
    return {
        width: 10,
        height: 10,
        style: {},
        parentElement: { clientWidth: 900 },
        closest(sel) {
            return sel === ".stage" ? { clientHeight: stageH } : null;
        },
        getContext: () => ctx,
    };
}

globalThis.window = { devicePixelRatio: 1 };
globalThis.document = {
    createElement: () => {
        const buffer = { width: 0, height: 0, getContext: () => ctx };
        buffers.push(buffer);
        return buffer;
    },
};
let now = 0;
const pending = [];
globalThis.requestAnimationFrame = (fn) => {
    pending.push(fn);
    return pending.length;
};
globalThis.cancelAnimationFrame = () => {};
globalThis.performance = { now: () => now };

function flush(ms) {
    const batch = pending.splice(0, pending.length);
    now += ms;
    batch.forEach((fn) => fn(now));
}

function fail(message) {
    console.error(message);
    process.exitCode = 1;
}

const paper = makeCanvas();
const frame = {
    uvPerMm: 7,
    pxPerMm: 96 / 25.4,
    pitchPx: 40,
    startSeconds: 0,
    visibleSeconds: 40,
    viewSeconds: 10,
    shownSeconds: 0,
    stripPixels: 800,
    count: 1,
    totalSeconds: 120,
    mmPerSec: 30,
    breaks: [12],
    channels: [],
};

trace.beginDraft(paper, frame);
trace.draftChannel(0, [0, 1, 0, -1], [0, 1, 0, -1], 0, false, "");
trace.commitDraft(paper, null);

const playXs = [];
trace.playFrom(0, 30);
for (let i = 0; i < 90; i++) {
    const before = draws.length;
    flush(16.7);
    if (draws.length > before)
        playXs.push(draws[draws.length - 1]);
}
trace.stopGlide();

if (playXs.length < 60)
    fail("play did not keep painting");
for (let i = 1; i < playXs.length; i++) {
    const step = playXs[i] - playXs[i - 1];
    if (step < -0.5 || step > 8)
        fail("play jumped by " + step);
}

draws.length = 0;
trace.playFrom(0, 0.2);
for (let i = 0; i < 40 && pending.length; i++)
    flush(16.7);
const ended = draws[draws.length - 1];
if (Math.abs(ended - 4) > 1)
    fail("play ended at " + ended + " instead of the gesture");
trace.stopGlide();

draws.length = 0;
for (const start of [0, 0.4, 0.8, 1.2, 2, 4, 8, 12]) {
    if (!trace.wheelTo(start))
        fail("wheel lost " + start);
    const expected = Math.round(start / 40 * 800);
    const actual = draws[draws.length - 1];
    if (actual !== expected)
        fail("wheel " + start + " drew " + actual + " not " + expected);
}
if (trace.wheelTo(50))
    fail("wheel past the strip pretended to show the new time");
if (draws[draws.length - 1] !== 600)
    fail("wheel past the strip left the edge");
if (!trace.wheelTo(6))
    fail("wheel back into the strip did not show");
if (!trace.wheelTo(0))
    fail("wheel back to zero did not show");

const opening = stageCanvas(700);
const short = {
    uvPerMm: 7,
    pxPerMm: 96 / 25.4,
    pitchPx: 10,
    startSeconds: 0,
    visibleSeconds: 16,
    viewSeconds: 16,
    shownSeconds: 0,
    stripPixels: 1800,
    traceHeight: 270,
    count: 27,
    totalSeconds: 3300,
    mmPerSec: 30,
    channels: [],
};
const beforeOpening = buffers.length;
trace.beginDraft(opening, short);
trace.commitDraft(opening, null);
const openingBuffer = buffers[beforeOpening];
if (!openingBuffer || openingBuffer.height !== 675 || opening.height !== 675)
    fail("opening strip height buffer " + (openingBuffer && openingBuffer.height) + " canvas " + opening.height);

const later = stageCanvas(700);
const beforeLater = buffers.length;
trace.beginDraft(later, { ...short, startSeconds: 144, shownSeconds: 144 });
const laterBuffer = buffers[beforeLater];
if (!laterBuffer || laterBuffer.height !== openingBuffer.height)
    fail("later strip height " + (laterBuffer && laterBuffer.height) + " differs from the opening");

if (blitMismatches.length)
    fail("horizontal copy scaled " + JSON.stringify(blitMismatches[0]));

function pathToFile(file) {
    const url = new URL("file:///" + file.replace(/\\/g, "/"));
    return url.href;
}
