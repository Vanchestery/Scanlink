let observer = null;
let videoLagSeconds = 0;
let videoAligned = false;
let videoAlignLabel = "";
let videoGeneration = 0;
let videoRoot = null;
let videoPicture = null;
let videoUrl = null;
let pendingSeconds = 0;
let seekPosted = false;
let videoScrubbing = false;
let videoDotNet = null;

export function bindVideo(panel, dotnet) {
    videoRoot = panel;
    videoDotNet = dotnet;
    videoPicture = panel.querySelector("[data-picture]");
    const file = panel.querySelector("[data-file]");
    const bar = panel.querySelector("[data-drag]");
    const handle = panel.querySelector("[data-resize]");
    const handleLeft = panel.querySelector("[data-resize-left]");
    file.addEventListener("change", () => {
        const chosen = file.files && file.files[0];
        file.value = "";
        if (!chosen) {
            return;
        }

        if (videoUrl) {
            URL.revokeObjectURL(videoUrl);
        }

        videoUrl = URL.createObjectURL(chosen);
        showVideoSource(videoUrl);
    });
    videoPicture.addEventListener("loadedmetadata", measureVideo);
    videoPicture.addEventListener("durationchange", measureVideo);
    videoPicture.addEventListener("play", paintVideoChrome);
    videoPicture.addEventListener("pause", paintVideoChrome);
    videoPicture.addEventListener("timeupdate", paintVideoClock);
    videoPicture.addEventListener("error", () => {
        const note = panel.querySelector("[data-note]");
        if (note) {
            note.classList.remove("off");
            note.textContent = "Файл не открылся";
        }
    });
    wireVideoControls(panel);
    dragVideo(bar, panel);
    scaleVideo(handle, panel, false);
    scaleVideo(handleLeft, panel, true);
}

export function openVideoUrl(url) {
    if (!videoPicture) {
        return;
    }

    if (videoUrl) {
        URL.revokeObjectURL(videoUrl);
        videoUrl = null;
    }

    showVideoSource(url);
}

function showVideoSource(src) {
    videoAligned = false;
    videoAlignLabel = "";
    const generation = ++videoGeneration;
    videoDotNet?.invokeMethodAsync("OnVideoCleared", generation);
    videoPicture.preload = "metadata";
    videoPicture.src = src;
    videoPicture.style.display = "block";
    const empty = videoRoot?.querySelector("[data-empty]");
    if (empty) {
        empty.style.display = "none";
    }

    videoPicture.pause();
    paintVideoChrome();
    applyVideo();
}

export function setVideoLag(seconds, label) {
    videoLagSeconds = Number(seconds) || 0;
    videoAlignLabel = label || "";
    videoAligned = true;
    applyVideo();
}

export function clearVideoLag() {
    videoAligned = false;
    videoAlignLabel = "";
    videoPicture?.pause();
}

export function playVideo() {
    if (!videoAligned || !videoPicture || !videoPicture.getAttribute("src")) {
        return;
    }

    const started = videoPicture.play();
    if (started && started.catch) {
        started.catch(() => {});
    }
}

export function pauseVideo() {
    videoPicture?.pause();
}

export function seekVideo(eegSeconds) {
    pendingSeconds = Number(eegSeconds) || 0;
    if (!videoPicture || seekPosted) {
        return;
    }

    seekPosted = true;
    requestAnimationFrame(() => {
        seekPosted = false;
        applyVideo();
    });
}

export function forgetVideo() {
    closeVideo();
    videoAligned = false;
    videoAlignLabel = "";
    const generation = ++videoGeneration;
    videoDotNet?.invokeMethodAsync("OnVideoCleared", generation);
    if (videoPicture) {
        videoPicture.style.display = "";
    }

    const empty = videoRoot?.querySelector("[data-empty]");
    if (empty) {
        empty.style.display = "";
    }

    paintVideoChrome();
}

export function closeVideo() {
    if (videoUrl) {
        URL.revokeObjectURL(videoUrl);
        videoUrl = null;
    }

    if (videoPicture) {
        videoPicture.pause();
        videoPicture.removeAttribute("src");
        videoPicture.load();
    }
}

function measureVideo() {
    if (!videoPicture) {
        return;
    }

    const duration = videoPicture.duration;
    if (!Number.isFinite(duration) || duration <= 0) {
        return;
    }

    applyVideo();
    paintVideoChrome();
    videoDotNet?.invokeMethodAsync("OnVideoLength", videoGeneration, duration);
}

function applyVideo() {
    if (!videoPicture || !videoRoot) {
        return;
    }

    if (!videoAligned) {
        paintVideoClock();
        return;
    }

    const raw = pendingSeconds - videoLagSeconds;
    const duration = Number.isFinite(videoPicture.duration) ? videoPicture.duration : null;
    let target = Math.max(0, raw);
    if (duration !== null) {
        target = Math.min(target, Math.max(0, duration - 0.2));
    }

    if (videoPicture.getAttribute("src") && videoPicture.readyState >= 1 && !videoScrubbing) {
        const drift = Math.abs(videoPicture.currentTime - target);
        const running = !videoPicture.paused && drift < 0.4;
        if (!running && drift > 0.03) {
            videoPicture.currentTime = target;
        }
    }

    paintVideoClock();

    const note = videoRoot.querySelector("[data-note]");
    if (!note) {
        return;
    }

    note.classList.remove("off");
    note.textContent = videoAlignLabel;
    if (note.disabled) {
        note.title = raw < -0.05 ? "Ждёт камеру" : "";
    } else {
        note.title = raw < -0.05 ? "Ждёт камеру. Изменить стыковку" : "Изменить стыковку";
    }
}

function paintVideoChrome() {
    if (!videoRoot || !videoPicture) {
        return;
    }

    const hasFile = !!videoPicture.getAttribute("src");
    const play = videoRoot.querySelector("[data-play]");
    const controls = videoRoot.querySelector("[data-controls]");
    const toggle = videoRoot.querySelector("[data-toggle]");
    if (play) {
        play.style.display = hasFile ? "grid" : "none";
        play.classList.toggle("is-playing", hasFile && !videoPicture.paused);
        play.setAttribute("aria-label", videoPicture.paused ? "Воспроизвести" : "Пауза");
    }

    if (controls) {
        controls.style.display = hasFile ? "flex" : "none";
    }

    if (toggle) {
        toggle.classList.toggle("is-playing", hasFile && !videoPicture.paused);
        toggle.setAttribute("aria-label", videoPicture.paused ? "Воспроизвести" : "Пауза");
    }
}

function paintVideoClock() {
    if (!videoRoot || !videoPicture) {
        return;
    }

    const now = videoRoot.querySelector("[data-now]");
    const scrub = videoRoot.querySelector("[data-scrub]");
    const shown = videoPicture.getAttribute("src") ? videoPicture.currentTime : 0;
    if (now) {
        now.textContent = clock(shown);
    }

    if (scrub && !videoScrubbing && Number.isFinite(videoPicture.duration) && videoPicture.duration > 0) {
        scrub.value = String(Math.round(shown / videoPicture.duration * 1000));
    }
}

function wireVideoControls(panel) {
    const play = panel.querySelector("[data-play]");
    const toggle = panel.querySelector("[data-toggle]");
    const scrub = panel.querySelector("[data-scrub]");
    const mute = panel.querySelector("[data-mute]");
    const full = panel.querySelector("[data-full]");
    const stage = panel.querySelector(".video-float-stage");
    const togglePlay = () => {
        if (!videoAligned || !videoPicture.getAttribute("src")) {
            return;
        }

        const start = videoPicture.paused;
        if (start) {
            const started = videoPicture.play();
            if (started && started.catch) {
                started.catch(() => {});
            }
        } else {
            videoPicture.pause();
        }

        videoDotNet?.invokeMethodAsync("OnPlayback", start);
    };
    play?.addEventListener("click", togglePlay);
    toggle?.addEventListener("click", togglePlay);
    scrub?.addEventListener("pointerdown", () => {
        videoScrubbing = true;
    });
    scrub?.addEventListener("pointerup", () => {
        videoScrubbing = false;
    });
    scrub?.addEventListener("change", () => {
        videoScrubbing = false;
    });
    scrub?.addEventListener("input", () => {
        if (!videoAligned || !Number.isFinite(videoPicture.duration)) {
            return;
        }

        const videoTime = Number(scrub.value) / 1000 * videoPicture.duration;
        videoPicture.currentTime = videoTime;
        paintVideoClock();
        videoDotNet?.invokeMethodAsync("OnVideoScrub", videoTime + videoLagSeconds);
    });
    mute?.addEventListener("click", () => {
        videoPicture.muted = !videoPicture.muted;
        mute.classList.toggle("is-muted", videoPicture.muted);
        mute.setAttribute("aria-label", videoPicture.muted ? "Включить звук" : "Выключить звук");
    });
    full?.addEventListener("click", () => {
        if (document.fullscreenElement) {
            document.exitFullscreen();
        } else {
            stage?.requestFullscreen();
        }
    });
}

let localFile = null;

export function keepFile(input) {
    localFile = input && input.files && input.files[0] ? input.files[0] : null;
    return localFile ? localFile.size : 0;
}

export async function readFileRange(start, end) {
    if (!localFile) {
        return new Uint8Array(0);
    }

    const from = Math.max(0, Number(start) || 0);
    const to = Math.min(localFile.size, Number(end) || 0);
    if (to <= from) {
        return new Uint8Array(0);
    }

    return new Uint8Array(await localFile.slice(from, to).arrayBuffer());
}

function clock(seconds) {
    const whole = Math.max(0, Math.floor(seconds));
    return Math.floor(whole / 60) + ":" + String(whole % 60).padStart(2, "0");
}

function fullClock(seconds) {
    const whole = Math.max(0, Math.floor(Number(seconds) || 0));
    const hours = Math.floor(whole / 3600);
    const minutes = Math.floor(whole / 60) % 60;
    const rest = whole % 60;
    if (hours > 0) {
        return hours + ":" + String(minutes).padStart(2, "0") + ":" + String(rest).padStart(2, "0");
    }
    return minutes + ":" + String(rest).padStart(2, "0");
}

function dragVideo(bar, panel) {
    let originX = 0;
    let originY = 0;
    let originLeft = 0;
    let originTop = 0;
    bar.addEventListener("pointerdown", (event) => {
        if (event.target.closest("button, label, input")) {
            return;
        }

        const rect = panel.getBoundingClientRect();
        panel.style.left = rect.left + "px";
        panel.style.top = rect.top + "px";
        panel.style.right = "auto";
        originX = event.clientX;
        originY = event.clientY;
        originLeft = rect.left;
        originTop = rect.top;
        bar.setPointerCapture(event.pointerId);
    });
    bar.addEventListener("pointermove", (event) => {
        if (!bar.hasPointerCapture(event.pointerId)) {
            return;
        }

        const left = originLeft + event.clientX - originX;
        const top = originTop + event.clientY - originY;
        panel.style.left = Math.max(8, Math.min(left, window.innerWidth - 80)) + "px";
        panel.style.top = Math.max(8, Math.min(top, window.innerHeight - 40)) + "px";
    });
}

function scaleVideo(handle, panel, fromLeft) {
    if (!handle) {
        return;
    }

    let originX = 0;
    let originY = 0;
    let originWidth = 0;
    let originHeight = 0;
    let originLeft = 0;
    handle.addEventListener("pointerdown", (event) => {
        event.stopPropagation();
        const rect = panel.getBoundingClientRect();
        originX = event.clientX;
        originY = event.clientY;
        originWidth = rect.width;
        originHeight = rect.height;
        originLeft = rect.left;
        if (fromLeft) {
            panel.style.left = rect.left + "px";
            panel.style.right = "auto";
        }

        handle.setPointerCapture(event.pointerId);
    });
    handle.addEventListener("pointermove", (event) => {
        if (!handle.hasPointerCapture(event.pointerId)) {
            return;
        }

        const height = Math.max(150, Math.min(originHeight + event.clientY - originY, window.innerHeight - panel.offsetTop - 8));
        if (fromLeft) {
            const dx = event.clientX - originX;
            let width = originWidth - dx;
            let left = originLeft + dx;
            if (width < 220) {
                width = 220;
                left = originLeft + originWidth - 220;
            }

            if (left < 8) {
                width -= 8 - left;
                left = 8;
            }

            panel.style.left = left + "px";
            panel.style.width = Math.max(220, width) + "px";
        } else {
            const width = Math.max(220, Math.min(originWidth + event.clientX - originX, window.innerWidth - panel.offsetLeft - 8));
            panel.style.width = width + "px";
        }

        panel.style.height = height + "px";
    });
}


export function watch(element, dotnet) {
    if (observer) {
        observer.disconnect();
    }

    observer = new ResizeObserver(() => {
        dotnet.invokeMethodAsync("OnCanvasResized");
    });
    observer.observe(element);
}

export function width(element) {
    return Math.floor(element.clientWidth);
}

export function height(element) {
    return Math.floor(element.clientHeight);
}

export function scrollbar(element) {
    return Math.max(0, element.offsetWidth - element.clientWidth);
}

export function padRight(element, px) {
    element.style.paddingRight = px + "px";
}

export function capture(element, pointerId) {
    element.setPointerCapture(pointerId);
}

let cachedCanvas = null;
let cachedFrame = null;
let strip = null;
let rulerCanvas = null;
let probeCanvas = null;
let playheadSeconds = null;

export function notePlayhead(seconds) {
    const value = Number(seconds);
    playheadSeconds = Number.isFinite(value) ? value : null;
}

export function clearPlayhead() {
    playheadSeconds = null;
}

let glide = null;
let glideDotnet = null;
let aimSeconds = NaN;
let motion = 1;
let stripCache = [];
let stripEpoch = 0;
let studyScaleCanvas = null;
let studyFrame = null;
let stripAskedAt = 0;

export function bindGlide(dotnet) {
    glideDotnet = dotnet;
}

export function playFrom(start, max) {
    stopGlide();
    const origin = Number(start) || 0;
    motion = 1;
    aimSeconds = origin;
    glide = {
        origin,
        elapsed: 0,
        max: Number(max) || 0,
        last: 0,
        lastUi: 0,
        raf: 0,
    };
    glide.raf = requestAnimationFrame(glideFrame);
}

export function stopGlide() {
    if (glide && glide.raf) {
        cancelAnimationFrame(glide.raf);
    }
    glide = null;
}

export function forgetStrips() {
    retireStrips();
}

export function dropStrips() {
    stopGlide();
    retireStrips();
    playheadSeconds = null;
    aimSeconds = NaN;
}

function retireStrips() {
    stripEpoch++;
    stripCache = [];
    strip = null;
}

function glideFrame(now) {
    if (!glide) {
        return;
    }

    if (!glide.last) {
        glide.last = now;
    }
    let step = (now - glide.last) / 1000;
    glide.last = now;
    if (!(step > 0)) {
        step = 0;
    }
    // A paint that blocks the frame must not skip the tape forward.
    if (step > 0.034) {
        step = 0.034;
    }
    glide.elapsed += step;
    let start = glide.origin + glide.elapsed;
    if (start >= glide.max - 0.001) {
        start = glide.max;
        notePlayhead(start);
        aimSeconds = start;
        revealExact(start);
        const dotnet = glideDotnet;
        glide = null;
        if (dotnet) {
            dotnet.invokeMethodAsync("OnGlide", start, true).catch(() => { });
        }
        return;
    }

    notePlayhead(start);
    aimSeconds = start;
    if (!revealExact(start)) {
        glide.elapsed -= step;
        start = glide.origin + glide.elapsed;
        notePlayhead(start);
        aimSeconds = start;
        askStrip();
    } else if (nearStripEdge(start)) {
        askStrip();
    }

    if (now - glide.lastUi >= 200) {
        glide.lastUi = now;
        if (glideDotnet) {
            glideDotnet.invokeMethodAsync("OnGlide", start, false).catch(() => { });
        }
    }
    glide.raf = requestAnimationFrame(glideFrame);
}

function askStrip() {
    const now = performance.now();
    if (now - stripAskedAt < 280 || !glideDotnet) {
        return;
    }
    stripAskedAt = now;
    const start = Number.isFinite(aimSeconds) ? aimSeconds : 0;
    glideDotnet.invokeMethodAsync("OnGlideNeed", start).catch(() => { });
}

export function wheelTo(start) {
    const next = Number(start);
    if (!Number.isFinite(next)) {
        return false;
    }
    if (Number.isFinite(aimSeconds) && Math.abs(next - aimSeconds) > 1e-4) {
        motion = next > aimSeconds ? 1 : -1;
    }
    aimSeconds = next;
    if (revealExact(next)) {
        return true;
    }
    holdEdge(next);
    return false;
}

export function busy(on) {
    document.querySelector(".busy")?.classList.toggle("on", !!on);
}

export function breathe() {
    return new Promise((resolve) => requestAnimationFrame(resolve));
}

export function letPaint() {
    return new Promise((resolve) => requestAnimationFrame(() => setTimeout(resolve, 0)));
}

export function blobUrl(bytes, type) {
    const blob = new Blob([bytes], { type: type || "application/pdf" });
    return URL.createObjectURL(blob);
}

export function revokeUrl(url) {
    if (url)
        URL.revokeObjectURL(url);
}

export function downloadFile(name, bytes) {
    const blob = new Blob([bytes], { type: "application/pdf" });
    const link = document.createElement("a");
    const url = URL.createObjectURL(blob);
    link.href = url;
    link.download = name;
    link.click();
    URL.revokeObjectURL(url);
}

let protocolPrint;

export function printPdf(bytes) {
    if (protocolPrint) {
        const previous = protocolPrint;
        protocolPrint = null;
        URL.revokeObjectURL(previous.dataset.url || "");
        previous.remove();
    }

    const blob = new Blob([bytes], { type: "application/pdf" });
    const url = URL.createObjectURL(blob);
    const frame = document.createElement("iframe");
    frame.dataset.url = url;
    frame.title = "Протокол ЭЭГ";
    frame.style.position = "fixed";
    frame.style.left = "0";
    frame.style.top = "0";
    frame.style.width = "210mm";
    frame.style.height = "297mm";
    frame.style.border = "0";
    frame.style.opacity = "0";
    frame.style.pointerEvents = "none";
    frame.src = url;
    document.body.appendChild(frame);
    protocolPrint = frame;
    return new Promise((resolve) => {
        let opened = false;
        const open = () => {
            if (opened) {
                return;
            }
            opened = true;
            resolve();
        };
        frame.onload = () => {
            const win = frame.contentWindow;
            if (!win) {
                open();
                return;
            }

            const done = () => {
                win.removeEventListener("afterprint", done);
                if (protocolPrint !== frame) {
                    return;
                }

                protocolPrint = null;
                URL.revokeObjectURL(url);
                frame.remove();
            };
            win.addEventListener("afterprint", done);
            window.setTimeout(() => {
                win.focus();
                win.print();
                open();
            }, 300);
        };
        window.setTimeout(open, 8000);
    });
}

export function printPage() {
    const canvas = document.querySelector(".paper canvas");
    const ruler = document.querySelector(".time-paper canvas");
    const labels = [...document.querySelectorAll(".sheet .label")];
    if (!canvas) {
        window.print();
        return;
    }

    const maxHeight = 540;
    const count = Math.max(1, labels.length);
    const pitch = Math.max(1, Math.floor(maxHeight / count));
    const saved = labels.map((label) => ({ height: label.style.height, fontSize: label.style.fontSize }));
    const previousWidth = canvas.style.width;
    const previousHeight = canvas.style.height;
    const previousRulerWidth = ruler ? ruler.style.width : "";
    labels.forEach((label) => {
        label.style.height = pitch + "px";
        label.style.fontSize = (pitch >= 16 ? 12 : 9) + "px";
    });
    const ratio = canvas.width / Math.max(1, canvas.height);
    const fittedHeight = pitch * count;
    canvas.style.height = fittedHeight + "px";
    const fittedWidth = Math.min(980, Math.round(fittedHeight * ratio));
    canvas.style.width = fittedWidth + "px";
    if (ruler) {
        ruler.style.width = fittedWidth + "px";
    }

    const restore = () => {
        canvas.style.width = previousWidth;
        canvas.style.height = previousHeight;
        if (ruler) {
            ruler.style.width = previousRulerWidth;
        }
        labels.forEach((label, index) => {
            label.style.height = saved[index].height;
            label.style.fontSize = saved[index].fontSize;
        });
        window.removeEventListener("afterprint", restore);
    };
    window.addEventListener("afterprint", restore);
    window.print();
}

export function moveMark(mark) {
    if (strip && cachedCanvas) {
        strip.mark = mark || null;
        revealAt(cachedCanvas, strip.shown);
        return;
    }

    if (!cachedCanvas || !cachedFrame) {
        return;
    }

    cachedFrame.mark = mark;
    paint(cachedCanvas, cachedFrame);
}

export function showCross(span) {
    const start = span && Number(span.startSeconds ?? span.StartSeconds);
    const end = span && Number(span.endSeconds ?? span.EndSeconds);
    const channel = span && Number(span.channel ?? span.Channel);
    const cross = Number.isFinite(start) && Number.isFinite(end) && Number.isFinite(channel)
        ? { startSeconds: start, endSeconds: end, channel }
        : null;
    if (strip && cachedCanvas) {
        strip.cross = cross;
        revealAt(cachedCanvas, strip.shown);
        return;
    }

    if (!cachedCanvas || !cachedFrame) {
        return;
    }

    cachedFrame.cross = cross;
    paint(cachedCanvas, cachedFrame);
}

export function reveal(startSeconds) {
    const start = Number(startSeconds);
    if (Number.isFinite(start)) {
        aimSeconds = start;
    }
    return revealExact(start);
}

function revealExact(start) {
    if (!cachedCanvas || !Number.isFinite(start)) {
        return false;
    }

    const hit = stripFor(start);
    if (!hit) {
        return false;
    }

    strip = hit;
    return revealAt(cachedCanvas, start, false);
}

function holdEdge(start) {
    let best = null;
    let bestDist = Infinity;
    stripCache.forEach((item) => {
        const frame = item.frame;
        const end = frame.startSeconds + frame.visibleSeconds;
        const min = frame.startSeconds;
        const max = Math.max(min, end - item.viewSeconds);
        const clamped = Math.min(Math.max(start, min), max);
        const dist = Math.abs(clamped - start);
        if (dist < bestDist) {
            bestDist = dist;
            best = { item, clamped };
        }
    });
    if (!best || !cachedCanvas) {
        return;
    }
    strip = best.item;
    revealAt(cachedCanvas, best.clamped, true);
}

function covers(entry, start) {
    if (!entry || !Number.isFinite(start)) {
        return false;
    }
    const frame = entry.frame;
    const end = frame.startSeconds + frame.visibleSeconds;
    return start >= frame.startSeconds - 0.03 && start + entry.viewSeconds <= end + 0.08;
}

function stripFor(start) {
    let best = null;
    let bestRoom = -Infinity;
    let bestHeight = -1;
    stripCache.forEach((item) => {
        if (!covers(item, start)) {
            return;
        }
        const end = item.frame.startSeconds + item.frame.visibleSeconds;
        const room = Math.min(start - item.frame.startSeconds, end - (start + item.viewSeconds));
        const height = item.size ? item.size.height : 0;
        const taller = height > bestHeight + 1;
        if (taller || (Math.abs(height - bestHeight) <= 1 && room > bestRoom)) {
            bestRoom = room;
            bestHeight = height;
            best = item;
        }
    });
    return best;
}

function nearStripEdge(start) {
    const entry = stripFor(start);
    if (!entry) {
        return true;
    }
    const frame = entry.frame;
    const end = frame.startSeconds + frame.visibleSeconds;
    const before = start - frame.startSeconds;
    const after = end - (start + entry.viewSeconds);
    const margin = entry.viewSeconds * 1.05;
    return motion < 0 ? before < margin : after < margin;
}

function rememberStrip(entry) {
    stripCache.push(entry);
    const aim = Number.isFinite(aimSeconds) ? aimSeconds : entry.shown;
    stripCache.sort((left, right) => {
        const leftMid = left.frame.startSeconds + left.frame.visibleSeconds / 2;
        const rightMid = right.frame.startSeconds + right.frame.visibleSeconds / 2;
        return Math.abs(leftMid - aim) - Math.abs(rightMid - aim);
    });
    stripCache = stripCache.slice(0, 3);
}

function coveredAim(entry) {
    if (covers(entry, playheadSeconds)) {
        return playheadSeconds;
    }
    if (covers(entry, aimSeconds)) {
        return aimSeconds;
    }
    const live = Number.isFinite(aimSeconds) ? aimSeconds : strip && strip.shown;
    if (!strip || !covers(strip, live)) {
        return Number.isFinite(live) ? live : entry.shown;
    }
    // A strip drawn before the paper had its height stays on screen for its
    // whole span. A taller one for that same time replaces it at once.
    if (covers(entry, live) && entry.size && strip.size && entry.size.height > strip.size.height + 1) {
        return live;
    }
    return null;
}

let draft = null;
let probes = [];
let rulerFrame = null;

const probePalette = ["#1d6b52", "#1d4e89", "#9a3412", "#6b3fa0", "#0f766e", "#a16207", "#9f1239", "#3f6212"];

export function setProbes(items) {
    probes = Array.isArray(items) ? items.flatMap((item) => {
        if (!item) {
            return [];
        }

        const start = Number(item.start ?? item.Start);
        const seconds = Number(item.seconds ?? item.Seconds);
        const name = item.name ?? item.Name;
        if (!(seconds > 0) || !name) {
            return [];
        }

        return [{ start, seconds, name: String(name) }];
    }) : [];
}

function adoptProbes(frame) {
    const items = frame && (frame.probes || frame.Probes);
    if (Array.isArray(items)) {
        setProbes(items);
    }
}

function probeColor(index) {
    return probePalette[index % probePalette.length];
}

function probeX(frame, width, seconds) {
    return ((seconds - frame.startSeconds) / frame.visibleSeconds) * width;
}

export function beginDraft(canvas, frame) {
    adoptProbes(frame);
    const size = paperSize(canvas, frame);
    const buffer = document.createElement("canvas");
    buffer.width = Math.floor(size.width * size.dpr);
    buffer.height = Math.floor(size.height * size.dpr);
    const ctx = buffer.getContext("2d");
    ctx.setTransform(size.dpr, 0, 0, size.dpr, 0, 0);
    const draftFrame = {
        uvPerMm: frame.uvPerMm,
        pxPerMm: frame.pxPerMm,
        pitchPx: frame.pitchPx,
        startSeconds: frame.startSeconds,
        visibleSeconds: frame.visibleSeconds,
        viewSeconds: numberOf(frame, "viewSeconds", "ViewSeconds"),
        shownSeconds: numberOf(frame, "shownSeconds", "ShownSeconds"),
        count: channelCount(frame),
        channels: [],
        mark: null,
        caliperUv: numberOf(frame, "caliperUv", "CaliperUv"),
        mmPerSec: numberOf(frame, "mmPerSec", "MmPerSec") || 30,
        totalSeconds: numberOf(frame, "totalSeconds", "TotalSeconds"),
        sheetSeconds: numberOf(frame, "sheetSeconds", "SheetSeconds"),
        notes: readNotes(frame),
    };
    drawPaper(ctx, size, draftFrame);
    const breaks = (frame && (frame.breaks || frame.Breaks)) || [];
    draft = { buffer, ctx, size, frame: draftFrame, breaks, epoch: stripEpoch };
}

export function draftChannel(index, lower, upper, unitsPerMm, clip, color) {
    if (!draft) {
        return;
    }

    const channel = {
        lower,
        upper,
        unitsPerMm: Number(unitsPerMm) || 0,
        clip: Boolean(clip),
        color: color ? String(color) : "",
    };
    draft.frame.channels[index] = channel;
    drawTrace(draft.ctx, draft.size, draft.frame, channel, index);
}

export function paintPacked(canvas, ruler, scale, lane, frame, packed, metas, mark) {
    if (!canvas || !frame || !packed || !metas || metas.length === 0) {
        return;
    }

    beginDraft(canvas, frame);
    const columns = Math.max(1, Math.floor(packed.length / 8 / metas.length));
    const view = new DataView(packed.buffer, packed.byteOffset, packed.byteLength);
    for (let index = 0; index < metas.length; index++) {
        const meta = metas[index] || {};
        const lower = new Array(columns);
        const upper = new Array(columns);
        const base = index * columns * 8;
        for (let x = 0; x < columns; x++) {
            const lo = view.getFloat32(base + x * 8, true);
            const hi = view.getFloat32(base + x * 8 + 4, true);
            lower[x] = Number.isNaN(lo) ? null : lo;
            upper[x] = Number.isNaN(hi) ? null : hi;
        }
        draftChannel(
            index,
            lower,
            upper,
            Number(meta.units ?? meta.Units) || 0,
            Boolean(meta.clip ?? meta.Clip),
            meta.color || meta.Color || "");
    }
    if (scale) {
        studyScaleCanvas = scale;
    }
    commitDraft(canvas, mark || null);
    const packedView = liveFrame(frame);
    if (ruler) {
        drawRuler(ruler, packedView);
    }
    if (lane) {
        drawProbeLane(lane, packedView);
    }
    if (scale) {
        drawStudyScale(scale, packedView);
    }
}

export async function paintWindow(canvas, ruler, scale, frame, order, mark) {
    if (!canvas || !frame || !order) {
        return;
    }

    const bytes = await loadWindowBytes(order);
    beginDraft(canvas, frame);
    if (!draft) {
        return;
    }

    renderWindow(bytes, order, (index, samples, range, lead) => {
        const units = numberOf(lead, "units", "Units");
        const clip = Boolean(lead.clip ?? lead.Clip);
        strokeSamples(
            draft.ctx,
            draft.size,
            draft.frame,
            samples,
            range.from,
            range.count,
            index,
            units,
            clip,
            lead.color || lead.Color || "");
        draft.frame.channels[index] = { clip };
    });
    if (scale) {
        studyScaleCanvas = scale;
    }
    commitDraft(canvas, mark || null);
    const windowView = liveFrame(frame);
    if (ruler) {
        drawRuler(ruler, windowView);
    }
    if (scale) {
        drawStudyScale(scale, windowView);
    }
}

function liveFrame(frame) {
    const start = strip && Number.isFinite(strip.shown)
        ? strip.shown
        : numberOf(frame, "shownSeconds", "ShownSeconds");
    return Object.assign({}, frame, { shownSeconds: start, ShownSeconds: start });
}

async function loadWindowBytes(order) {
    const source = order.source || order.Source;
    if (source === "study") {
        const id = order.studyId || order.StudyId || "";
        const start = numberOf(order, "readStart", "ReadStart");
        const seconds = numberOf(order, "readSeconds", "ReadSeconds");
        const url = "api/studies/" + encodeURIComponent(id)
            + "/samples?start=" + start
            + "&seconds=" + seconds;
        const response = await fetch(url, { credentials: "same-origin", cache: "no-store" });
        if (!response.ok) {
            throw new Error("Окно записи не открылось.");
        }
        return new Uint8Array(await response.arrayBuffer());
    }

    const from = numberOf(order, "byteFrom", "ByteFrom");
    const to = numberOf(order, "byteTo", "ByteTo");
    const bytes = await readFileRange(from, to);
    if (!bytes || bytes.length < to - from) {
        throw new Error("Кусок файла не прочитался.");
    }
    return bytes;
}

function renderWindow(bytes, order, draw) {
    const cache = orderSignals(bytes, order);
    const leads = order.leads || order.Leads || [];
    for (let index = 0; index < leads.length; index++) {
        const lead = leads[index];
        const samples = takeLead(cache, lead, order);
        const factor = numberOf(lead, "factor", "Factor");
        if (Number.isFinite(factor) && factor !== 1) {
            for (let i = 0; i < samples.length; i++) {
                samples[i] *= factor;
            }
        }
        applyStages(samples, lead.stages || lead.Stages || []);
        const range = sliceRange(order, numberOf(lead, "rate", "Rate"), samples.length);
        draw(index, samples, range, lead);
    }
}

function orderSignals(bytes, order) {
    if ((order.source || order.Source) === "study") {
        return decodeStudy(bytes);
    }

    const cache = new Map();
    const signals = order.signals || order.Signals || [];
    signals.forEach((signal) => {
        cache.set(signal.index ?? signal.Index, decodeFileSignal(bytes, order, signal));
    });
    return cache;
}

function decodeStudy(bytes) {
    const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
    if (bytes.length < 24 || bytes[0] !== 83 || bytes[1] !== 76 || bytes[2] !== 87 || bytes[3] !== 49) {
        throw new Error("Окно записи не открылось.");
    }

    let offset = 20;
    const count = view.getInt32(offset, true);
    offset += 4;
    const cache = new Map();
    for (let i = 0; i < count; i++) {
        const index = view.getInt32(offset, true);
        offset += 4;
        offset += 8;
        const countSamples = view.getInt32(offset, true);
        offset += 4;
        const samples = new Float64Array(countSamples);
        for (let n = 0; n < countSamples; n++) {
            samples[n] = view.getFloat32(offset, true);
            offset += 4;
        }
        cache.set(index, samples);
    }
    return cache;
}

function decodeFileSignal(bytes, order, signal) {
    const rate = numberOf(signal, "rate", "Rate");
    const start = numberOf(order, "readStart", "ReadStart");
    const seconds = numberOf(order, "readSeconds", "ReadSeconds");
    const startIndex = sampleIndex(start, rate);
    const count = Math.max(0, sampleIndex(start + seconds, rate) - startIndex);
    const samples = new Float64Array(count);
    samples.fill(NaN);
    const recordSeconds = numberOf(order, "recordSeconds", "RecordSeconds");
    const records = numberOf(order, "records", "Records");
    if (count === 0 || recordSeconds <= 0 || records <= 0) {
        return samples;
    }

    const windowOnsets = order.onsets || order.Onsets;
    const broken = Array.isArray(windowOnsets) && windowOnsets.length > 0;
    let first = 0;
    let last = -1;
    if (broken) {
        first = numberOf(order, "recordIndex", "RecordIndex");
        last = first + windowOnsets.length - 1;
    } else {
        first = Math.floor(start / recordSeconds);
        if (first < 0) {
            first = 0;
        }
        if (first >= records) {
            first = records - 1;
        }
        last = Math.floor((start + seconds - 1e-9) / recordSeconds);
        if (last < first) {
            last = first;
        }
        if (last >= records) {
            last = records - 1;
        }
    }

    const width = numberOf(order, "bytesPerSample", "BytesPerSample");
    const origin = numberOf(order, "dataOrigin", "DataOrigin");
    const stride = numberOf(order, "recordBytes", "RecordBytes");
    const from = numberOf(order, "byteFrom", "ByteFrom");
    const per = numberOf(signal, "samplesPerRecord", "SamplesPerRecord");
    const signalOffset = numberOf(signal, "offset", "Offset");
    const windowEnd = start + seconds;
    for (let record = first; record <= last; record++) {
        const recordStart = broken ? Number(windowOnsets[record - first]) : record * recordSeconds;
        if (recordStart + recordSeconds <= start || recordStart >= windowEnd) {
            continue;
        }

        const recordIndex = sampleIndex(recordStart, rate);
        const pos = origin + record * stride + signalOffset - from;
        for (let i = 0; i < per; i++) {
            const output = recordIndex + i - startIndex;
            if (output < 0 || output >= count) {
                continue;
            }
            const at = pos + i * width;
            if (at < 0 || at + width > bytes.length) {
                continue;
            }
            samples[output] = physical(readDigital(bytes, at, width), signal);
        }
    }
    return samples;
}

function sampleIndex(time, rate) {
    return Math.round(time * rate);
}

function readDigital(bytes, offset, width) {
    if (width === 2) {
        const value = bytes[offset] | (bytes[offset + 1] << 8);
        return value & 0x8000 ? value - 0x10000 : value;
    }

    let value = bytes[offset] | (bytes[offset + 1] << 8) | (bytes[offset + 2] << 16);
    if (value & 0x800000) {
        value |= 0xFF000000;
    }
    return value | 0;
}

function physical(digital, signal) {
    const span = numberOf(signal, "digitalSpan", "DigitalSpan");
    const min = numberOf(signal, "physicalMin", "PhysicalMin");
    if (span === 0) {
        return min;
    }

    return (digital - numberOf(signal, "digitalMin", "DigitalMin")) / span * numberOf(signal, "physicalSpan", "PhysicalSpan") + min;
}

function takeLead(cache, lead, order) {
    const left = cache.get(lead.a ?? lead.A);
    const rightIndex = lead.b ?? lead.B;
    const count = left ? left.length : Math.max(0, sampleIndex(numberOf(order, "readStart", "ReadStart") + numberOf(order, "readSeconds", "ReadSeconds"), numberOf(lead, "rate", "Rate")) - sampleIndex(numberOf(order, "readStart", "ReadStart"), numberOf(lead, "rate", "Rate")));
    const samples = new Float64Array(count);
    if (!left) {
        samples.fill(NaN);
        return samples;
    }
    if (!(rightIndex >= 0)) {
        samples.set(left);
        return samples;
    }

    const right = cache.get(rightIndex);
    const shared = right ? Math.min(left.length, right.length) : 0;
    for (let i = 0; i < shared; i++) {
        const a = left[i];
        const b = right[i];
        samples[i] = a !== a || b !== b ? NaN : a - b;
    }
    for (let i = shared; i < samples.length; i++) {
        samples[i] = NaN;
    }
    return samples;
}

function applyStages(samples, stages) {
    if (!stages || stages.length === 0 || samples.length < 8) {
        return;
    }

    let finite = true;
    for (let i = 0; i < samples.length; i++) {
        if (samples[i] !== samples[i]) {
            finite = false;
            break;
        }
    }
    if (finite) {
        stages.forEach((step) => zeroPhase(samples, step));
        return;
    }

    let index = 0;
    while (index < samples.length) {
        while (index < samples.length && samples[index] !== samples[index]) {
            index++;
        }
        const start = index;
        while (index < samples.length && samples[index] === samples[index]) {
            index++;
        }
        const length = index - start;
        if (length < 8) {
            continue;
        }
        const segment = samples.subarray(start, start + length);
        const copy = new Float64Array(segment);
        stages.forEach((step) => zeroPhase(copy, step));
        segment.set(copy);
    }
}

function zeroPhase(samples, step) {
    const count = samples.length;
    const pad = Math.min(count - 1, Math.max(64, Math.floor(count / 10)));
    if (pad < 1) {
        return;
    }

    const length = count + pad * 2;
    const extended = new Float64Array(length);
    for (let i = 0; i < pad; i++) {
        extended[pad - 1 - i] = 2 * samples[0] - samples[i + 1];
    }
    extended.set(samples, pad);
    for (let i = 0; i < pad; i++) {
        extended[pad + count + i] = 2 * samples[count - 1] - samples[count - 2 - i];
    }
    biquad(extended, length, step);
    reverseSamples(extended, length);
    biquad(extended, length, step);
    reverseSamples(extended, length);
    samples.set(extended.subarray(pad, pad + count));
}

function biquad(samples, count, step) {
    const b0 = step[0];
    const b1 = step[1];
    const b2 = step[2];
    const a1 = step[3];
    const a2 = step[4];
    let x1 = 0;
    let x2 = 0;
    let y1 = 0;
    let y2 = 0;
    for (let i = 0; i < count; i++) {
        const x = samples[i];
        const y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
        x2 = x1;
        x1 = x;
        y2 = y1;
        y1 = y;
        samples[i] = y;
    }
}

function reverseSamples(samples, count) {
    for (let i = 0, j = count - 1; i < j; i++, j--) {
        const swap = samples[i];
        samples[i] = samples[j];
        samples[j] = swap;
    }
}

function sliceRange(order, rate, length) {
    const readStart = numberOf(order, "readStart", "ReadStart");
    const origin = numberOf(order, "origin", "Origin");
    const span = numberOf(order, "span", "Span");
    if (rate <= 0 || length <= 0 || span <= 0) {
        return { from: 0, count: 0 };
    }

    let from = sampleIndex(origin, rate) - sampleIndex(readStart, rate);
    let count = sampleIndex(origin + span, rate) - sampleIndex(origin, rate);
    if (from < 0) {
        count += from;
        from = 0;
    }
    if (from >= length || count <= 0) {
        return { from: Math.max(0, Math.min(from, length)), count: 0 };
    }
    if (from + count > length) {
        count = length - from;
    }
    return { from, count };
}

function columnMids(samples, from, count, columns, visit) {
    if (count <= 0 || columns <= 0) {
        return;
    }

    for (let column = 0; column < columns; column++) {
        let start = Math.floor(column * count / columns);
        let end = Math.floor((column + 1) * count / columns);
        if (end <= start) {
            end = Math.min(count, start + 1);
        }
        let min = Infinity;
        let max = -Infinity;
        let any = false;
        for (let i = start; i < end; i++) {
            const value = samples[from + i];
            if (value !== value) {
                continue;
            }
            any = true;
            if (value < min) {
                min = value;
            }
            if (value > max) {
                max = value;
            }
        }
        if (any) {
            visit(column, (min + max) / 2);
        }
    }
}

function strokeSamples(ctx, size, frame, samples, from, count, index, unitsPerMm, clip, color) {
    if (count <= 0) {
        return;
    }

    const { width, pitch } = size;
    const baseline = index * pitch + pitch / 2;
    const units = unitsPerMm > 0 ? unitsPerMm : frame.uvPerMm;
    const pxPerUv = frame.pxPerMm / units;
    if (clip) {
        ctx.save();
        ctx.beginPath();
        ctx.rect(0, index * pitch, width, pitch);
        ctx.clip();
    }
    ctx.beginPath();
    ctx.strokeStyle = color || "#1e3a8a";
    ctx.lineWidth = 1;
    ctx.lineCap = "round";
    ctx.lineJoin = "round";
    let previous = null;
    columnMids(samples, from, count, width, (column, mid) => {
        const y = baseline - mid * pxPerUv;
        const pixel = column + 0.5;
        if (previous === null) {
            ctx.moveTo(pixel, y);
        } else {
            ctx.lineTo(pixel, y);
        }
        previous = y;
    });
    ctx.stroke();
    if (clip) {
        ctx.restore();
    }
}

export function cancelDraft() {
    draft = null;
}

export function commitDraft(canvas, mark) {
    if (!draft) {
        return;
    }

    const { buffer, ctx, size, frame, breaks, epoch } = draft;
    frame.mark = mark || null;
    draft = null;
    if (epoch !== stripEpoch) {
        return;
    }
    drawBreaks(ctx, size, frame);
    drawProbes(ctx, size, frame);
    drawNotes(ctx, size, frame);
    cachedCanvas = canvas;
    cachedFrame = frame;
    const viewSeconds = numberOf(frame, "viewSeconds", "ViewSeconds") || frame.visibleSeconds;
    const shown = numberOf(frame, "shownSeconds", "ShownSeconds");
    const entry = {
        buffer,
        size,
        frame,
        viewWidth: size.viewWidth || size.width,
        viewSeconds,
        shown,
        mark: frame.mark,
        cross: null,
        breaks: breaks || [],
    };
    rememberStrip(entry);
    const head = coveredAim(entry);
    if (head === null) {
        return;
    }
    strip = entry;
    revealAt(canvas, head, false);
}

export function draw(canvas, frame) {
    cachedCanvas = canvas;
    cachedFrame = frame;
    paint(canvas, frame);
}

function labelStackHeight(canvas) {
    const sheet = canvas && canvas.closest ? canvas.closest(".sheet") : null;
    const labels = sheet ? sheet.querySelector(".labels") : null;
    return labels ? labels.offsetHeight : 0;
}

function stageClientHeight(canvas) {
    if (!canvas || !canvas.closest) {
        return 0;
    }
    const stage = canvas.closest(".stage");
    return stage ? stage.clientHeight : 0;
}

function fitLabels(canvas, count, pitch) {
    const sheet = canvas && canvas.closest ? canvas.closest(".sheet") : null;
    const labels = sheet ? sheet.querySelectorAll(".label") : null;
    if (!labels || labels.length !== count || !(pitch > 0)) {
        return;
    }
    const font = pitch >= 20 ? 13 : pitch >= 14 ? 11 : 9;
    labels.forEach((label) => {
        label.style.height = pitch + "px";
        label.style.fontSize = font + "px";
    });
}

function paperSize(canvas, frame) {
    const dpr = window.devicePixelRatio || 1;
    const viewWidth = Math.max(1, canvas.parentElement.clientWidth);
    const stripPixels = numberOf(frame, "stripPixels", "StripPixels");
    const width = stripPixels > 0 ? stripPixels : viewWidth;
    let pitch = frame.pitchPx;
    const count = channelCount(frame);
    const trace = numberOf(frame, "traceHeight", "TraceHeight");
    const byRows = pitch > 0 && count > 0 ? pitch * count : 0;
    let height = Math.max(trace, byRows);
    const stageH = stageClientHeight(canvas);
    if (stageH > height + 1 && count > 0) {
        pitch = Math.max(1, Math.floor(stageH / count));
        height = pitch * count;
        fitLabels(canvas, count, pitch);
    }
    return { dpr, width, height, pitch, count, viewWidth };
}

function asView(frame, startSeconds) {
    const viewSeconds = numberOf(frame, "viewSeconds", "ViewSeconds");
    if (!(viewSeconds > 0)) {
        return frame;
    }

    return Object.assign({}, frame, {
        startSeconds,
        visibleSeconds: viewSeconds,
    });
}

function revealAt(canvas, startSeconds, hold) {
    if (!strip || !Number.isFinite(startSeconds)) {
        return false;
    }

    const frame = strip.frame;
    const viewSeconds = strip.viewSeconds;
    const end = frame.startSeconds + frame.visibleSeconds;
    if (startSeconds < frame.startSeconds - 0.03 || startSeconds + viewSeconds > end + 0.08) {
        return false;
    }

    const viewWidth = strip.viewWidth;
    const size = strip.size;
    const take = Math.max(0, Math.min(viewSeconds, end - startSeconds));
    // The strip is already painted at the paper's pixels per second. Copy that
    // rectangle across without scaling, or the seam squeezes time and drops seconds.
    const sx = frame.visibleSeconds > 0 ? ((startSeconds - frame.startSeconds) / frame.visibleSeconds) * size.width : 0;
    const sourceWidth = Math.min(Math.max(0, size.width - sx), frame.visibleSeconds > 0 ? (take / frame.visibleSeconds) * size.width : viewWidth);
    const stack = labelStackHeight(canvas);
    const stageH = stageClientHeight(canvas);
    let viewH = size.height;
    if (stack > viewH + 1 && (stageH <= 0 || stack <= stageH + 1)) {
        viewH = stack;
    }
    const viewSize = { dpr: size.dpr, width: viewWidth, height: viewH, pitch: size.pitch, count: size.count };
    const pxW = Math.floor(viewWidth * size.dpr);
    const pxH = Math.floor(viewH * size.dpr);
    if (canvas.width !== pxW || canvas.height !== pxH) {
        place(canvas, viewSize);
    } else {
        canvas.style.width = viewWidth + "px";
        canvas.style.height = viewH + "px";
    }
    const ctx = canvas.getContext("2d");
    ctx.setTransform(size.dpr, 0, 0, size.dpr, 0, 0);
    ctx.fillStyle = "#f3edd6";
    ctx.fillRect(0, 0, viewWidth, viewH);
    ctx.setTransform(1, 0, 0, 1, 0, 0);
    const buffer = strip.buffer;
    let sxPx = Math.round(sx * size.dpr);
    let swPx = Math.max(1, Math.round(sourceWidth * size.dpr));
    let shPx = Math.min(buffer.height, Math.max(1, Math.floor(size.height * size.dpr)));
    if (sxPx < 0) {
        swPx += sxPx;
        sxPx = 0;
    }
    if (sxPx >= buffer.width || shPx < 1 || buffer.height < 1) {
        return false;
    }
    if (sxPx + swPx > buffer.width) {
        swPx = buffer.width - sxPx;
    }
    if (swPx > canvas.width) {
        swPx = canvas.width;
    }
    if (shPx > buffer.height) {
        shPx = buffer.height;
    }
    if (swPx < 1) {
        return false;
    }
    const destH = Math.max(1, canvas.height);
    ctx.imageSmoothingEnabled = destH !== shPx;
    ctx.drawImage(
        buffer,
        sxPx,
        0,
        swPx,
        shPx,
        0,
        0,
        swPx,
        destH);
    const view = asView(frame, startSeconds);
    view.viewSeconds = 0;
    view.ViewSeconds = 0;
    view.mark = strip.mark;
    view.cross = strip.cross;
    if (strip.breaks && strip.breaks.length) {
        view.breaks = strip.breaks;
        view.Breaks = strip.breaks;
    }
    ctx.setTransform(size.dpr, 0, 0, size.dpr, 0, 0);
    drawCalipers(ctx, viewSize, view);
    drawMark(ctx, viewSize, view);
    drawCross(ctx, viewSize, view);
    drawSheetCut(ctx, viewSize, view);
    strip.shown = startSeconds;
    if (rulerCanvas) {
        drawRuler(rulerCanvas, view);
    }
    if (probeCanvas) {
        drawProbeLane(probeCanvas, view);
    }
    if (!hold) {
        panChrome(startSeconds);
    }
    return true;
}

function panChrome(startSeconds) {
    if (!studyScaleCanvas || !studyFrame || studyDrag) {
        return;
    }
    drawStudyScale(studyScaleCanvas, Object.assign({}, studyFrame, {
        shownSeconds: startSeconds,
        ShownSeconds: startSeconds,
    }));
}

function channelCount(frame) {
    const listed = frame.channels ? frame.channels.length : 0;
    return listed || frame.count || 0;
}

function place(canvas, size) {
    canvas.style.width = size.width + "px";
    canvas.style.height = size.height + "px";
    canvas.width = Math.floor(size.width * size.dpr);
    canvas.height = Math.floor(size.height * size.dpr);
}

function paint(canvas, frame) {
    adoptProbes(frame);
    const size = paperSize(canvas, frame);
    place(canvas, size);
    const ctx = canvas.getContext("2d");
    ctx.setTransform(size.dpr, 0, 0, size.dpr, 0, 0);
    drawPaper(ctx, size, frame);
    frame.channels.forEach((channel, index) => drawTrace(ctx, size, frame, channel, index));
    drawProbes(ctx, size, frame);
    drawNotes(ctx, size, frame);
    drawCalipers(ctx, size, frame);
    drawMark(ctx, size, frame);
    drawCross(ctx, size, frame);
}

function drawPaper(ctx, size, frame) {
    const { width, height, pitch, count } = size;
    ctx.clearRect(0, 0, width, height);
    ctx.fillStyle = "#f3edd6";
    ctx.fillRect(0, 0, width, height);
    drawProbeCaption(ctx, size, frame);

    const seconds = frame.visibleSeconds;
    const screen = numberOf(frame, "viewSeconds", "ViewSeconds");
    const step = (screen > 0 ? screen : seconds) > 40 ? 5 : 1;
    ctx.strokeStyle = "#e4d9b8";
    ctx.lineWidth = 1;
    ctx.beginPath();
    for (let t = Math.ceil(frame.startSeconds / step) * step; t <= frame.startSeconds + seconds + 1e-6; t += step) {
        const x = ((t - frame.startSeconds) / seconds) * width;
        if (x < 0 || x > width) {
            continue;
        }
        ctx.moveTo(Math.round(x) + 0.5, 0);
        ctx.lineTo(Math.round(x) + 0.5, height);
    }
    ctx.stroke();

    ctx.strokeStyle = "#e7dcc0";
    ctx.beginPath();
    for (let index = 0; index < count; index++) {
        const baseline = index * pitch + pitch / 2;
        ctx.moveTo(0, baseline + 0.5);
        ctx.lineTo(width, baseline + 0.5);
    }
    ctx.stroke();
}

function drawTrace(ctx, size, frame, channel, index) {
    if (!channel) {
        return;
    }

    const { width, pitch } = size;
    const baseline = index * pitch + pitch / 2;
    const units = channel.unitsPerMm > 0 ? channel.unitsPerMm : frame.uvPerMm;
    const pxPerUv = frame.pxPerMm / units;
    const lower = channel.lower;
    const upper = channel.upper;
    if (channel.clip) {
        ctx.save();
        ctx.beginPath();
        ctx.rect(0, index * pitch, width, pitch);
        ctx.clip();
    }
    ctx.beginPath();
    ctx.strokeStyle = channel.color || "#1e3a8a";
    ctx.lineWidth = 1;
    ctx.lineCap = "round";
    ctx.lineJoin = "round";
    let previous = null;
    for (let x = 0; x < lower.length; x++) {
        const lo = lower[x];
        const hi = upper[x];
        if (lo === null || hi === null || Number.isNaN(lo) || Number.isNaN(hi)) {
            previous = null;
            continue;
        }

        const mid = baseline - ((lo + hi) / 2) * pxPerUv;
        const pixel = x + 0.5;
        if (previous === null) {
            ctx.moveTo(pixel, mid);
        } else {
            ctx.lineTo(pixel, mid);
        }
        previous = mid;
    }
    ctx.stroke();
    if (channel.clip) {
        ctx.restore();
    }
}

function numberOf(frame, camel, pascal) {
    const value = Number(frame && (frame[camel] ?? frame[pascal]));
    return Number.isFinite(value) ? value : 0;
}

function readNotes(frame) {
    const items = frame && (frame.notes || frame.Notes);
    if (!Array.isArray(items)) {
        return [];
    }

    return items.flatMap((item) => {
        if (!item) {
            return [];
        }

        const start = Number(item.start ?? item.Start);
        const end = Number(item.end ?? item.End);
        if (!Number.isFinite(start) || !Number.isFinite(end)) {
            return [];
        }

        return [{
            start,
            end,
            channel: Number(item.channel ?? item.Channel ?? -1),
            name: String(item.name ?? item.Name ?? ""),
            circle: Boolean(item.circle ?? item.Circle),
            amplitude: Number(item.amplitude ?? item.Amplitude) || 0,
            top: Number(item.top ?? item.Top) || 0,
            bottom: Number(item.bottom ?? item.Bottom) || 0,
        }];
    });
}

function drawCalipers(ctx, size, frame) {
    const uv = frame.caliperUv;
    if (!(uv > 0) || !frame.uvPerMm || !size.count) {
        return;
    }

    const { width, pitch, count } = size;
    const pxPerUv = frame.pxPerMm / frame.uvPerMm;
    const bar = uv * pxPerUv;
    const x = width - 14;
    ctx.save();
    ctx.strokeStyle = "#1a1a1a";
    ctx.fillStyle = "#1a1a1a";
    ctx.lineWidth = 1.25;
    ctx.font = "11px Segoe UI, sans-serif";
    ctx.textAlign = "right";
    ctx.textBaseline = "middle";
    let lastEeg = -1;
    for (let index = 0; index < count; index++) {
        if (frame.channels && frame.channels[index] && frame.channels[index].clip) {
            continue;
        }
        lastEeg = index;
        const baseline = index * pitch + pitch / 2;
        ctx.beginPath();
        ctx.moveTo(x, baseline);
        ctx.lineTo(x, baseline - bar);
        ctx.moveTo(x - 4, baseline);
        ctx.lineTo(x + 4, baseline);
        ctx.moveTo(x - 4, baseline - bar);
        ctx.lineTo(x + 4, baseline - bar);
        ctx.stroke();
    }

    const last = (lastEeg < 0 ? count - 1 : lastEeg) * pitch + pitch / 2;
    if (lastEeg >= 0) {
        ctx.fillText(Math.round(uv) + " мкВ", x - 8, last);
    }
    const second = frame.pxPerMm * (frame.mmPerSec || 30);
    const y = count * pitch - 8;
    ctx.beginPath();
    ctx.moveTo(width - 18 - second, y);
    ctx.lineTo(width - 18, y);
    ctx.moveTo(width - 18 - second, y - 3);
    ctx.lineTo(width - 18 - second, y + 3);
    ctx.moveTo(width - 18, y - 3);
    ctx.lineTo(width - 18, y + 3);
    ctx.stroke();
    ctx.textBaseline = "bottom";
    ctx.fillText("1 с", width - 22, y - 4);
    ctx.restore();
}

function drawNotes(ctx, size, frame) {
    const notes = frame.notes || [];
    if (!notes.length || !frame.visibleSeconds) {
        return;
    }

    const { width, height } = size;
    ctx.save();
    notes.forEach((note) => {
        const x0 = probeX(frame, width, note.start);
        const x1 = probeX(frame, width, note.end);
        const left = Math.min(x0, x1);
        const box = Math.max(Math.abs(x1 - x0), 2);
        if (left > width || left + box < 0) {
            return;
        }

        ctx.fillStyle = "rgba(244, 196, 160, 0.45)";
        ctx.fillRect(left, 0, box, height);
        const frameTop = note.bottom > note.top ? note.top * height : 0;
        if (note.bottom > note.top) {
            ctx.strokeStyle = "#000000";
            ctx.lineWidth = 1.75;
            strokeFrame(ctx, left, frameTop, frameTop + (note.bottom - note.top) * height, box);
        }

        if (!note.name) {
            return;
        }

        const labelTop = note.bottom > note.top ? frameTop : 0;
        ctx.save();
        ctx.fillStyle = "#9a3412";
        ctx.font = "12px Segoe UI, sans-serif";
        ctx.textAlign = "left";
        const gap = 4;
        const breadth = 14;
        const outsideLeft = left - gap - breadth >= 2;
        ctx.translate(outsideLeft ? left - gap : left + box + gap, labelTop);
        ctx.rotate(Math.PI / 2);
        ctx.textBaseline = outsideLeft ? "top" : "bottom";
        ctx.fillText(note.name, 0, 0);
        ctx.restore();
    });
    ctx.restore();
}

function drawMark(ctx, size, frame) {
    const mark = frame.mark;
    if (!mark) {
        return;
    }

    const { width, pitch, height } = size;
    const seconds = frame.visibleSeconds;

    const x0 = ((mark.startSeconds - frame.startSeconds) / seconds) * width;
    const x1 = ((mark.endSeconds - frame.startSeconds) / seconds) * width;
    const left = Math.min(x0, x1);
    const box = Math.max(Math.abs(x1 - x0), 1);
    if (mark.channel < 0) {
        ctx.save();
        ctx.fillStyle = "rgba(244, 196, 160, 0.38)";
        ctx.fillRect(left, 0, box, height);
        const y0 = Number(mark.top ?? mark.Top);
        const y1 = Number(mark.bottom ?? mark.Bottom);
        if (Number.isFinite(y0) && Number.isFinite(y1)) {
            ctx.strokeStyle = "#000000";
            ctx.lineWidth = 1.75;
            strokeFrame(ctx, left, y0, y1, box, pitch);
        }
        ctx.restore();
        return;
    }

    const top = mark.channel * pitch;
    ctx.save();
    ctx.strokeStyle = "#9a3412";
    ctx.lineWidth = 1;
    ctx.setLineDash([3, 3]);
    const inset = pitch > 8 ? 2 : 0;
    ctx.strokeRect(left + 0.5, top + inset + 0.5, box, Math.max(1, pitch - inset * 2));
    ctx.setLineDash([]);
    if (mark.text) {
        ctx.font = "12px Segoe UI, sans-serif";
        const text = mark.text;
        const tw = ctx.measureText(text).width + 10;
        const tx = Math.min(Math.max(left, 4), Math.max(4, width - tw - 4));
        const ty = top > 20 ? top - 2 : top + pitch + 16;
        ctx.fillStyle = "rgba(255, 252, 245, 0.94)";
        ctx.fillRect(tx, ty - 14, tw, 18);
        ctx.fillStyle = "#1c2430";
        ctx.textAlign = "left";
        ctx.textBaseline = "bottom";
        ctx.fillText(text, tx + 5, ty);
    }
    ctx.restore();
}

function strokeFrame(ctx, x, y0, y1, width, pitch) {
    let top = Math.min(y0, y1);
    let height = Math.abs(y1 - y0);
    if (pitch && height < pitch * 0.45) {
        top = (y0 + y1) / 2 - pitch / 2;
        height = pitch;
    }

    height = Math.max(10, height);
    const radius = Math.min(14, width / 2, height / 2);
    ctx.beginPath();
    ctx.roundRect(x + 0.5, top + 0.5, Math.max(2, width), height, radius);
    ctx.stroke();
}

function drawCross(ctx, size, frame) {
    const cross = frame.cross;
    if (!cross || !frame.visibleSeconds || cross.channel < 0 || cross.channel >= size.count) {
        return;
    }

    const { width, pitch } = size;
    const x0 = ((cross.startSeconds - frame.startSeconds) / frame.visibleSeconds) * width;
    const x1 = ((cross.endSeconds - frame.startSeconds) / frame.visibleSeconds) * width;
    const y = cross.channel * pitch + pitch / 2;
    ctx.save();
    ctx.strokeStyle = "#1f8a3b";
    ctx.lineWidth = 2.25;
    ctx.lineCap = "round";
    ctx.beginPath();
    ctx.moveTo(x0, y);
    ctx.lineTo(x1, y);
    ctx.stroke();
    ctx.restore();
}

function probeSpan(frame, width, probe) {
    const x0 = probeX(frame, width, probe.start);
    const x1 = probeX(frame, width, probe.start + probe.seconds);
    return {
        x0,
        x1,
        left: Math.max(0, Math.min(x0, x1)),
        right: Math.min(width, Math.max(x0, x1)),
    };
}

function drawProbeCaption(ctx, size, frame) {
    if (!probes.length || !frame.visibleSeconds) {
        return;
    }

    const { width } = size;
    const band = 18;
    ctx.save();
    ctx.font = "12px Segoe UI, sans-serif";
    ctx.textBaseline = "middle";
    probes.forEach((probe, index) => {
        const span = probeSpan(frame, width, probe);
        if (span.right - span.left < 0.5) {
            return;
        }

        const color = probeColor(index);
        ctx.fillStyle = color + "55";
        ctx.fillRect(span.left, 0, span.right - span.left, band);
        ctx.save();
        ctx.beginPath();
        ctx.rect(span.left, 0, span.right - span.left, band);
        ctx.clip();
        const text = probe.name;
        const tw = ctx.measureText(text).width;
        let x = Math.max(span.left + 6, 6);
        if (x + tw > span.right - 4) {
            x = Math.max(span.left + 4, span.right - tw - 4);
        }
        ctx.fillStyle = "rgba(255, 252, 245, 0.94)";
        ctx.fillRect(x - 3, 3, tw + 6, band - 6);
        ctx.fillStyle = color;
        ctx.textAlign = "left";
        ctx.fillText(text, x, band / 2);
        ctx.restore();
    });
    ctx.restore();
}

function drawProbes(ctx, size, frame) {
    if (!probes.length || !frame.visibleSeconds) {
        return;
    }

    const { width, height } = size;
    ctx.save();
    ctx.lineWidth = 1.5;
    probes.forEach((probe, index) => {
        const span = probeSpan(frame, width, probe);
        if (span.right - span.left < 0.5) {
            return;
        }

        ctx.strokeStyle = probeColor(index);
        ctx.beginPath();
        if (span.x0 >= 0 && span.x0 <= width) {
            ctx.moveTo(Math.round(span.x0) + 0.5, 0);
            ctx.lineTo(Math.round(span.x0) + 0.5, height);
        }
        if (span.x1 >= 0 && span.x1 <= width) {
            ctx.moveTo(Math.round(span.x1) + 0.5, 0);
            ctx.lineTo(Math.round(span.x1) + 0.5, height);
        }
        ctx.stroke();
    });
    ctx.restore();
}

export function drawProbeLane(canvas, frame) {
    probeCanvas = canvas;
    if (!canvas || !canvas.parentElement || !frame) {
        return;
    }
    if (numberOf(frame, "viewSeconds", "ViewSeconds") > 0) {
        frame = asView(frame, numberOf(frame, "shownSeconds", "ShownSeconds"));
    }
    adoptProbes(frame);
    const dpr = window.devicePixelRatio || 1;
    const width = Math.max(1, canvas.parentElement.clientWidth);
    const height = frame.probeLanePx || 22;
    canvas.style.width = width + "px";
    canvas.style.height = height + "px";
    canvas.width = Math.floor(width * dpr);
    canvas.height = Math.floor(height * dpr);

    const ctx = canvas.getContext("2d");
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    ctx.clearRect(0, 0, width, height);
    ctx.fillStyle = "#f3edd6";
    ctx.fillRect(0, 0, width, height);
    if (!probes.length || !frame.visibleSeconds) {
        return;
    }

    ctx.font = "12px Segoe UI, sans-serif";
    ctx.textBaseline = "middle";
    ctx.lineWidth = 1.5;
    probes.forEach((probe, index) => {
        const span = probeSpan(frame, width, probe);
        if (span.right - span.left < 0.5) {
            return;
        }

        const color = probeColor(index);
        ctx.fillStyle = color + "33";
        ctx.fillRect(span.left, 0, span.right - span.left, height);
        ctx.strokeStyle = color;
        ctx.beginPath();
        if (span.x0 >= 0 && span.x0 <= width) {
            ctx.moveTo(Math.round(span.x0) + 0.5, 0);
            ctx.lineTo(Math.round(span.x0) + 0.5, height);
        }
        if (span.x1 >= 0 && span.x1 <= width) {
            ctx.moveTo(Math.round(span.x1) + 0.5, 0);
            ctx.lineTo(Math.round(span.x1) + 0.5, height);
        }
        ctx.stroke();

        ctx.save();
        ctx.beginPath();
        ctx.rect(span.left, 0, span.right - span.left, height);
        ctx.clip();
        const text = probe.name;
        const tw = ctx.measureText(text).width;
        let x = Math.max(span.left + 6, 6);
        if (x + tw > span.right - 4) {
            x = Math.max(span.left + 4, span.right - tw - 4);
        }
        ctx.fillStyle = "rgba(255, 252, 245, 0.94)";
        ctx.fillRect(x - 3, 3, tw + 6, height - 6);
        ctx.fillStyle = color;
        ctx.textAlign = "left";
        ctx.fillText(text, x, height / 2);
        ctx.restore();
    });
}

function drawRulerProbes(ctx, width, height, frame) {
    if (!probes.length || !frame.visibleSeconds) {
        return;
    }

    probes.forEach((probe, index) => {
        const x0 = probeX(frame, width, probe.start);
        const x1 = probeX(frame, width, probe.start + probe.seconds);
        const left = Math.max(0, Math.min(x0, x1));
        const right = Math.min(width, Math.max(x0, x1));
        if (right - left < 0.5) {
            return;
        }

        ctx.fillStyle = probeColor(index) + "66";
        ctx.fillRect(left, 0, right - left, height);
    });
}

function probeAt(frame, width, x) {
    if (!frame || !frame.visibleSeconds) {
        return null;
    }

    const seconds = frame.startSeconds + (x / width) * frame.visibleSeconds;
    for (let index = probes.length - 1; index >= 0; index--) {
        const probe = probes[index];
        if (seconds >= probe.start && seconds <= probe.start + probe.seconds) {
            return probe.name;
        }
    }

    return null;
}

function showProbeTip(text, x, y) {
    let tip = document.querySelector(".probe-tip");
    if (!tip) {
        tip = document.createElement("div");
        tip.className = "probe-tip";
        document.body.appendChild(tip);
    }

    if (!text) {
        tip.hidden = true;
        return;
    }

    tip.hidden = false;
    tip.textContent = text;
    tip.style.left = Math.round(x + 12) + "px";
    tip.style.top = Math.round(y - 28) + "px";
}

function watchProbeTip(canvas) {
    if (canvas.dataset.probeTip) {
        return;
    }

    canvas.dataset.probeTip = "1";
    canvas.addEventListener("mousemove", (event) => {
        const width = canvas.getBoundingClientRect().width || 1;
        const name = probeAt(rulerFrame, width, event.offsetX);
        showProbeTip(name, event.clientX, event.clientY);
    });
    canvas.addEventListener("mouseleave", () => showProbeTip("", 0, 0));
}

export function drawRuler(canvas, frame) {
    rulerCanvas = canvas;
    if (!canvas || !canvas.parentElement || !frame) {
        return;
    }
    if (numberOf(frame, "viewSeconds", "ViewSeconds") > 0) {
        frame = asView(frame, numberOf(frame, "shownSeconds", "ShownSeconds"));
    }
    adoptProbes(frame);
    rulerFrame = frame;
    watchProbeTip(canvas);
    const dpr = window.devicePixelRatio || 1;
    const width = Math.max(1, canvas.parentElement.clientWidth);
    const height = 22;

    canvas.style.width = width + "px";
    canvas.style.height = height + "px";
    canvas.width = Math.floor(width * dpr);
    canvas.height = Math.floor(height * dpr);

    const ctx = canvas.getContext("2d");
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    ctx.clearRect(0, 0, width, height);
    ctx.fillStyle = "#f7f4ea";
    ctx.fillRect(0, 0, width, height);
    drawRulerProbes(ctx, width, height, frame);

    const seconds = frame.visibleSeconds;
    const step = scaleStep(seconds, width);
    ctx.strokeStyle = "#d9cba8";
    ctx.beginPath();
    for (let t = Math.ceil(frame.startSeconds / step) * step; t <= frame.startSeconds + seconds + 1e-6; t += step) {
        const x = ((t - frame.startSeconds) / seconds) * width;
        if (x < 0 || x > width) {
            continue;
        }
        ctx.moveTo(Math.round(x) + 0.5, 0);
        ctx.lineTo(Math.round(x) + 0.5, 6);
    }
    ctx.stroke();
    ctx.fillStyle = "#3d4a5c";
    ctx.font = "13px Segoe UI, sans-serif";
    ctx.textAlign = "center";
    ctx.textBaseline = "middle";
    for (let t = Math.ceil(frame.startSeconds / step) * step; t <= frame.startSeconds + seconds + 1e-6; t += step) {
        const x = ((t - frame.startSeconds) / seconds) * width;
        if (x < 36 || x > width - 36) {
            continue;
        }
        ctx.fillText(scaleClock(t), Math.round(x), 14);
    }
    drawBreakMarks(ctx, width, height, frame);
    drawSheetMark(ctx, width, height, frame);
}

function scaleClock(seconds) {
    const whole = Math.max(0, Math.round(Number(seconds) || 0));
    const hour = Math.floor(whole / 3600);
    const minute = Math.floor(whole / 60) % 60;
    const second = whole % 60;
    const pair = (value) => (value < 10 ? "0" : "") + value;
    return hour + ":" + pair(minute) + ":" + pair(second);
}

function readBreaks(frame) {
    const items = frame && (frame.breaks || frame.Breaks);
    return Array.isArray(items) ? items : [];
}

function drawBreaks(ctx, size, frame) {
    const seconds = frame.visibleSeconds;
    if (!(seconds > 0)) {
        return;
    }

    const breaks = readBreaks(frame);
    if (!breaks.length) {
        return;
    }

    ctx.save();
    ctx.strokeStyle = "#6b2424";
    ctx.lineWidth = 1.5;
    ctx.beginPath();
    breaks.forEach((time) => {
        const x = ((Number(time) - frame.startSeconds) / seconds) * size.width;
        if (x < -1 || x > size.width + 1) {
            return;
        }
        const px = Math.round(x) + 0.5;
        ctx.moveTo(px, 0);
        ctx.lineTo(px, size.height);
    });
    ctx.stroke();
    ctx.restore();
}

function drawBreakMarks(ctx, width, height, frame) {
    const seconds = frame.visibleSeconds;
    if (!(seconds > 0)) {
        return;
    }

    const breaks = readBreaks(frame);
    if (!breaks.length) {
        return;
    }

    ctx.save();
    ctx.strokeStyle = "#6b2424";
    ctx.lineWidth = 1.75;
    ctx.beginPath();
    breaks.forEach((time) => {
        const x = ((Number(time) - frame.startSeconds) / seconds) * width;
        if (x < -1 || x > width + 1) {
            return;
        }
        const px = Math.round(x) + 0.5;
        ctx.moveTo(px, 0);
        ctx.lineTo(px, height);
    });
    ctx.stroke();
    ctx.restore();
}

function sheetCrop(frame) {
    const page = numberOf(frame, "sheetSeconds", "SheetSeconds");
    if (!(page > 0) || !(frame.visibleSeconds > 0)) {
        return 0;
    }

    const total = numberOf(frame, "totalSeconds", "TotalSeconds");
    const room = total > 0 ? Math.max(0, total - frame.startSeconds) : frame.visibleSeconds;
    return Math.min(frame.visibleSeconds, page, room);
}

function drawSheetCut(ctx, size, frame) {
    const crop = sheetCrop(frame);
    if (!(crop > 0) || crop >= frame.visibleSeconds - 0.05) {
        return;
    }

    const x = (crop / frame.visibleSeconds) * size.width;
    if (x < 8 || x > size.width - 8) {
        return;
    }

    ctx.save();
    ctx.strokeStyle = "#1b6ec2";
    ctx.globalAlpha = 0.85;
    ctx.lineWidth = 1.25;
    ctx.setLineDash([4, 4]);
    ctx.beginPath();
    ctx.moveTo(Math.round(x) + 0.5, 0);
    ctx.lineTo(Math.round(x) + 0.5, size.height);
    ctx.stroke();
    ctx.restore();
}

function drawSheetMark(ctx, width, height, frame) {
    const crop = sheetCrop(frame);
    if (!(crop > 0)) {
        return;
    }

    const x = Math.max(12, Math.min(width - 12, (crop / frame.visibleSeconds) * width));
    ctx.save();
    ctx.fillStyle = "rgba(27, 110, 194, 0.22)";
    ctx.fillRect(0, height - 3, x, 3);
    ctx.strokeStyle = "#1b6ec2";
    ctx.lineWidth = 1.25;
    ctx.beginPath();
    ctx.moveTo(Math.round(x) + 0.5, 0);
    ctx.lineTo(Math.round(x) + 0.5, height);
    ctx.stroke();
    drawCamera(ctx, x, height / 2);
    ctx.restore();
}

function drawCamera(ctx, x, y) {
    ctx.save();
    ctx.translate(x, y);
    ctx.fillStyle = "#f7f4ea";
    ctx.fillRect(-8, -6, 16, 12);
    ctx.strokeStyle = "#1b6ec2";
    ctx.lineWidth = 1.4;
    ctx.strokeRect(-6.5, -3.5, 13, 8);
    ctx.beginPath();
    ctx.arc(0, 0.6, 2, 0, Math.PI * 2);
    ctx.stroke();
    ctx.beginPath();
    ctx.moveTo(-2.5, -3.5);
    ctx.lineTo(-1, -5.5);
    ctx.lineTo(2.5, -5.5);
    ctx.lineTo(3.5, -3.5);
    ctx.stroke();
    ctx.restore();
}

export function setSheet(seconds) {
    const value = Number(seconds);
    if (!Number.isFinite(value) || !strip || !strip.frame) {
        return;
    }

    strip.frame.sheetSeconds = value;
    if (cachedCanvas) {
        revealAt(cachedCanvas, strip.shown);
    }
}

let studyDrag = false;

function studyShown(frame, input) {
    if (studyDrag && input) {
        const live = Number(input.value);
        if (Number.isFinite(live)) {
            return live;
        }
    }

    return numberOf(frame, "shownSeconds", "ShownSeconds");
}

export function drawStudyScale(canvas, frame) {
    studyFrame = frame;
    adoptProbes(frame);
    const duration = frame.totalSeconds || frame.TotalSeconds || 0;
    const dpr = window.devicePixelRatio || 1;
    const width = Math.max(1, canvas.parentElement.clientWidth);
    const height = 18;
    canvas.style.width = width + "px";
    canvas.style.height = height + "px";
    canvas.width = Math.floor(width * dpr);
    canvas.height = Math.floor(height * dpr);

    const ctx = canvas.getContext("2d");
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    ctx.clearRect(0, 0, width, height);
    ctx.fillStyle = "#e7dcc0";
    ctx.fillRect(0, 0, width, height);
    if (duration > 0) {
        probes.forEach((probe, index) => {
            const x0 = (probe.start / duration) * width;
            const x1 = ((probe.start + probe.seconds) / duration) * width;
            const left = Math.max(0, Math.min(x0, x1));
            const right = Math.min(width, Math.max(x0, x1));
            if (right - left < 0.5) {
                return;
            }

            ctx.fillStyle = probeColor(index);
            ctx.fillRect(left, 0, right - left, height);
        });
        readBreaks(frame).forEach((time) => {
            const x = (Number(time) / duration) * width;
            if (x < -1 || x > width + 1) {
                return;
            }
            ctx.strokeStyle = "#6b2424";
            ctx.lineWidth = 1.75;
            ctx.beginPath();
            ctx.moveTo(Math.round(x) + 0.5, 0);
            ctx.lineTo(Math.round(x) + 0.5, height);
            ctx.stroke();
        });
    }

    const input = canvas.parentElement.querySelector("input.scrub");
    const shown = studyShown(frame, input);
    const view = numberOf(frame, "viewSeconds", "ViewSeconds") || numberOf(frame, "visibleSeconds", "VisibleSeconds");
    let windowPx = 48;
    if (duration > 0 && view > 0) {
        const x = Math.max(0, Math.min(width - 8, (shown / duration) * width));
        const w = Math.max(12, Math.min(width - x, (view / duration) * width));
        windowPx = w;
        ctx.fillStyle = "rgba(27, 110, 194, 0.28)";
        ctx.fillRect(x, 1, w, height - 2);
        ctx.strokeStyle = "#1b6ec2";
        ctx.lineWidth = 1;
        ctx.strokeRect(x + 0.5, 1.5, Math.max(1, w - 1), height - 3);
    }

    if (input) {
        input.style.setProperty("--window", Math.round(windowPx) + "px");
    }
    watchStudyTip(input, duration, view);
}

function probeAtStudy(duration, width, x) {
    if (!duration) {
        return null;
    }

    const seconds = (x / width) * duration;
    for (let index = probes.length - 1; index >= 0; index--) {
        const probe = probes[index];
        if (seconds >= probe.start && seconds <= probe.start + probe.seconds) {
            return probe;
        }
    }

    return null;
}

function watchStudyTip(input, duration, view) {
    if (!input) {
        return;
    }

    input.dataset.studyDuration = String(duration);
    input.dataset.studyView = String(view || 0);
    if (input.dataset.studyTip) {
        return;
    }

    input.dataset.studyTip = "1";
    input.addEventListener("pointerdown", () => {
        studyDrag = true;
    });
    window.addEventListener("pointerup", () => {
        studyDrag = false;
    });
    window.addEventListener("pointercancel", () => {
        studyDrag = false;
    });
    input.addEventListener("input", () => {
        const canvas = input.parentElement && input.parentElement.querySelector("canvas");
        if (!canvas || !studyFrame) {
            return;
        }
        drawStudyScale(canvas, studyFrame);
    });
    input.addEventListener("mousemove", (event) => {
        const width = input.getBoundingClientRect().width || 1;
        const duration = Number(input.dataset.studyDuration) || 0;
        const seconds = duration > 0 ? (event.offsetX / width) * duration : 0;
        const probe = probeAtStudy(duration, width, event.offsetX);
        const time = fullClock(seconds);
        showProbeTip(probe ? time + " · " + probe.name : time, event.clientX, event.clientY);
    });
    input.addEventListener("mouseleave", () => showProbeTip("", 0, 0));
}

function scaleStep(seconds, width) {
    if (!(seconds > 0)) {
        return 1;
    }

    const room = width / seconds;
    const steps = [1, 5, 10, 30, 60, 300, 600, 1800, 3600, 7200, 21600];
    for (let index = 0; index < steps.length; index++) {
        if (steps[index] * room >= 72) {
            return steps[index];
        }
    }

    return 21600;
}

export function drawIntegrated(canvas, frame) {
    if (!canvas || !frame) {
        return;
    }

    adoptProbes(frame);
    const size = paperSize(canvas, frame);
    place(canvas, size);
    const ctx = canvas.getContext("2d");
    ctx.setTransform(size.dpr, 0, 0, size.dpr, 0, 0);
    const width = size.width;
    const height = size.height;
    const pitch = size.pitch;
    const count = size.count;
    ctx.fillStyle = "#f3edd6";
    ctx.fillRect(0, 0, width, height);

    const seconds = frame.visibleSeconds;
    if (seconds > 0) {
        const step = scaleStep(seconds, width);
        ctx.strokeStyle = "#e4d9b8";
        ctx.lineWidth = 1;
        ctx.beginPath();
        for (let t = Math.ceil(frame.startSeconds / step) * step; t <= frame.startSeconds + seconds + 1e-6; t += step) {
            const x = ((t - frame.startSeconds) / seconds) * width;
            if (x < 0 || x > width) {
                continue;
            }
            ctx.moveTo(Math.round(x) + 0.5, 0);
            ctx.lineTo(Math.round(x) + 0.5, height);
        }
        ctx.stroke();
    }

    const places = frame.markPlace || frame.MarkPlace || [];
    const texts = frame.markText || frame.MarkText || [];
    const channels = frame.channels || frame.Channels || [];
    channels.forEach((channel, index) => {
        if (!channel || index >= count) {
            return;
        }
        drawIntegratedBand(ctx, width, index * pitch, pitch, channel.lower || channel.Lower || [], channel.upper || channel.Upper || [], places, texts);
    });

    ctx.strokeStyle = "#e0d3b0";
    ctx.lineWidth = 1;
    ctx.beginPath();
    for (let index = 0; index <= count; index++) {
        const y = Math.round(index * pitch) + 0.5;
        ctx.moveTo(0, y);
        ctx.lineTo(width, y);
    }
    ctx.stroke();
    drawProbes(ctx, size, frame);

    const cursor = numberOf(frame, "cursorSeconds", "CursorSeconds");
    if ((frame.hasCursor || frame.HasCursor) && seconds > 0) {
        const x = ((cursor - frame.startSeconds) / seconds) * width;
        if (x >= 0 && x <= width) {
            ctx.strokeStyle = "#1a1a1a";
            ctx.lineWidth = 1;
            ctx.beginPath();
            ctx.moveTo(Math.round(x) + 0.5, 0);
            ctx.lineTo(Math.round(x) + 0.5, height);
            ctx.stroke();
        }
    }
}

function drawIntegratedBand(ctx, width, rowTop, pitch, lower, upper, places, texts) {
    ctx.save();
    ctx.beginPath();
    ctx.rect(0, rowTop, width, pitch);
    ctx.clip();
    const yOf = (place) => rowTop + pitch - place * pitch;
    ctx.fillStyle = "rgba(30, 58, 138, 0.72)";
    let run = -1;
    const flush = (end) => {
        if (run < 0 || end - run < 1) {
            return;
        }
        ctx.beginPath();
        ctx.moveTo(run + 0.5, yOf(upper[run]));
        for (let x = run + 1; x < end; x++) {
            ctx.lineTo(x + 0.5, yOf(upper[x]));
        }
        for (let x = end - 1; x >= run; x--) {
            ctx.lineTo(x + 0.5, yOf(lower[x]));
        }
        ctx.closePath();
        ctx.fill();
    };
    for (let x = 0; x <= lower.length; x++) {
        const ok = x < lower.length && lower[x] >= 0 && upper[x] >= 0 && Number.isFinite(lower[x]) && Number.isFinite(upper[x]);
        if (ok && run < 0) {
            run = x;
        }
        if (!ok && run >= 0) {
            flush(x);
            run = -1;
        }
    }

    ctx.strokeStyle = "#1e3a8a";
    ctx.lineWidth = 1;
    ctx.lineJoin = "round";
    ctx.lineCap = "round";
    strokeIntegratedEdge(ctx, upper, yOf);
    strokeIntegratedEdge(ctx, lower, yOf);

    ctx.strokeStyle = "rgba(247, 244, 234, 0.85)";
    ctx.lineWidth = 1;
    ctx.beginPath();
    for (let i = 0; i < places.length; i++) {
        const y = yOf(places[i]);
        ctx.moveTo(0, Math.round(y) + 0.5);
        ctx.lineTo(width, Math.round(y) + 0.5);
    }
    ctx.stroke();

    ctx.font = "13px Segoe UI, sans-serif";
    ctx.textAlign = "right";
    ctx.textBaseline = "middle";
    let lastY = -100;
    for (let i = places.length - 1; i >= 0; i--) {
        const y = yOf(places[i]);
        const text = texts[i] || "";
        if (!text || y < rowTop + 8 || y > rowTop + pitch - 8 || Math.abs(y - lastY) < 16) {
            continue;
        }
        lastY = y;
        const tw = ctx.measureText(text).width;
        ctx.fillStyle = "rgba(247, 244, 234, 0.94)";
        ctx.fillRect(width - tw - 12, y - 9, tw + 8, 18);
        ctx.fillStyle = "#1e3a8a";
        ctx.fillText(text, width - 8, y);
    }
    ctx.restore();
}

function strokeIntegratedEdge(ctx, edge, yOf) {
    ctx.beginPath();
    let pen = false;
    for (let x = 0; x < edge.length; x++) {
        if (!(edge[x] >= 0) || !Number.isFinite(edge[x])) {
            pen = false;
            continue;
        }
        const y = yOf(edge[x]);
        if (!pen) {
            ctx.moveTo(x + 0.5, y);
            pen = true;
        } else {
            ctx.lineTo(x + 0.5, y);
        }
    }
    ctx.stroke();
}

export function placeLabelMenu(menu, canvas, frame, timebar) {
    const canvasRect = canvas.getBoundingClientRect();
    const barTop = timebar && typeof timebar.getBoundingClientRect === "function"
        ? timebar.getBoundingClientRect().top
        : window.innerHeight;
    const gap = 8;
    const limitTop = gap;
    const limitBottom = Math.max(limitTop + 120, Math.min(window.innerHeight - gap, barTop - gap));
    const room = limitBottom - limitTop;
    const menuRect = menu.getBoundingClientRect();
    const width = menuRect.width || 240;
    const height = Math.min(menuRect.height || 320, room);
    const frameLeft = canvasRect.left + (frame.x || 0);
    const frameTop = canvasRect.top + (frame.y || 0);
    const frameRight = frameLeft + (frame.width || 0);
    let left = frameRight + gap;
    if (left + width > window.innerWidth - gap) {
        left = frameLeft - gap - width;
    }
    left = Math.max(gap, Math.min(left, window.innerWidth - gap - width));
    let top = frameTop;
    if (top + height > limitBottom) {
        top = limitBottom - height;
    }
    if (top < limitTop) {
        top = limitTop;
    }
    return { left, top, maxHeight: room };
}

export function choiceBox(element) {
    const rect = element.getBoundingClientRect();
    return {
        top: rect.top,
        bottom: rect.bottom,
        left: rect.left,
        width: rect.width,
        viewHeight: window.innerHeight,
    };
}
