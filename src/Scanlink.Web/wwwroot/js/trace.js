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
        videoAligned = false;
        videoAlignLabel = "";
        const generation = ++videoGeneration;
        videoDotNet?.invokeMethodAsync("OnVideoCleared", generation);
        videoPicture.src = videoUrl;
        videoPicture.style.display = "block";
        const empty = panel.querySelector("[data-empty]");
        if (empty) {
            empty.style.display = "none";
        }

        videoPicture.pause();
        paintVideoChrome();
        applyVideo();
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

function clock(seconds) {
    const whole = Math.max(0, Math.floor(seconds));
    return Math.floor(whole / 60) + ":" + String(whole % 60).padStart(2, "0");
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

export function busy(on) {
    document.querySelector(".busy")?.classList.toggle("on", !!on);
}

export function breathe() {
    return new Promise((resolve) => requestAnimationFrame(resolve));
}

export function printProtocol() {
    document.body.classList.add("protocol-print");
    const restore = () => {
        document.body.classList.remove("protocol-print");
        window.removeEventListener("afterprint", restore);
    };
    window.addEventListener("afterprint", restore);
    window.print();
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
    if (!cachedCanvas || !cachedFrame) {
        return;
    }

    cachedFrame.mark = mark;
    paint(cachedCanvas, cachedFrame);
}

let draft = null;

export function beginDraft(canvas, frame) {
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
        count: channelCount(frame),
        channels: [],
        mark: null,
    };
    drawPaper(ctx, size, draftFrame);
    draft = { buffer, ctx, size, frame: draftFrame };
}

export function draftChannel(index, lower, upper) {
    if (!draft) {
        return;
    }

    const channel = { lower, upper };
    draft.frame.channels[index] = channel;
    drawTrace(draft.ctx, draft.size, draft.frame, channel, index);
}

export function cancelDraft() {
    draft = null;
}

export function commitDraft(canvas, mark) {
    if (!draft) {
        return;
    }

    const { buffer, size, frame } = draft;
    frame.mark = mark || null;
    draft = null;
    place(canvas, size);
    const ctx = canvas.getContext("2d");
    ctx.setTransform(1, 0, 0, 1, 0, 0);
    ctx.drawImage(buffer, 0, 0);
    ctx.setTransform(size.dpr, 0, 0, size.dpr, 0, 0);
    drawMark(ctx, size, frame);
    cachedCanvas = canvas;
    cachedFrame = frame;
}

export function draw(canvas, frame) {
    cachedCanvas = canvas;
    cachedFrame = frame;
    paint(canvas, frame);
}

function paperSize(canvas, frame) {
    const dpr = window.devicePixelRatio || 1;
    const width = Math.max(1, canvas.parentElement.clientWidth);
    const pitch = frame.pitchPx;
    const count = channelCount(frame);
    const height = Math.max(pitch, count * pitch);
    return { dpr, width, height, pitch, count };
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
    const size = paperSize(canvas, frame);
    place(canvas, size);
    const ctx = canvas.getContext("2d");
    ctx.setTransform(size.dpr, 0, 0, size.dpr, 0, 0);
    drawPaper(ctx, size, frame);
    frame.channels.forEach((channel, index) => drawTrace(ctx, size, frame, channel, index));
    drawMark(ctx, size, frame);
}

function drawPaper(ctx, size, frame) {
    const { width, height, pitch, count } = size;
    ctx.clearRect(0, 0, width, height);
    ctx.fillStyle = "#f3edd6";
    ctx.fillRect(0, 0, width, height);

    const seconds = frame.visibleSeconds;
    const step = seconds > 40 ? 5 : 1;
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
    const pxPerUv = frame.pxPerMm / frame.uvPerMm;
    const lower = channel.lower;
    const upper = channel.upper;
    ctx.beginPath();
    ctx.strokeStyle = "#1e3a8a";
    ctx.lineWidth = 1;
    let drawing = false;
    for (let x = 0; x < lower.length; x++) {
        const lo = lower[x];
        const hi = upper[x];
        if (lo === null || hi === null || Number.isNaN(lo) || Number.isNaN(hi)) {
            drawing = false;
            continue;
        }

        const yTop = baseline - hi * pxPerUv;
        const yBottom = baseline - lo * pxPerUv;
        const pixel = x + 0.5;
        if (!drawing) {
            ctx.moveTo(pixel, yTop);
            drawing = true;
        }
        ctx.lineTo(pixel, yTop);
        ctx.lineTo(pixel, yBottom);
    }
    ctx.stroke();
}

function drawMark(ctx, size, frame) {
    const mark = frame.mark;
    if (!mark) {
        return;
    }

    const { width, pitch } = size;
    const seconds = frame.visibleSeconds;

    const x0 = ((mark.startSeconds - frame.startSeconds) / seconds) * width;
    const x1 = ((mark.endSeconds - frame.startSeconds) / seconds) * width;
    const left = Math.min(x0, x1);
    const box = Math.max(Math.abs(x1 - x0), 1);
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

export function drawRuler(canvas, frame) {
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

    const seconds = frame.visibleSeconds;
    const step = seconds > 40 ? 5 : 1;
    ctx.font = "11px Segoe UI, sans-serif";
    ctx.fillStyle = "#3d4a5c";
    ctx.textAlign = "center";
    ctx.textBaseline = "middle";
    ctx.strokeStyle = "#d9cba8";
    ctx.beginPath();
    for (let t = Math.ceil(frame.startSeconds / step) * step; t <= frame.startSeconds + seconds + 1e-6; t += step) {
        const x = ((t - frame.startSeconds) / seconds) * width;
        if (x < 0 || x > width) {
            continue;
        }
        ctx.moveTo(Math.round(x) + 0.5, 0);
        ctx.lineTo(Math.round(x) + 0.5, 6);
        if (x >= 16 && x <= width - 16) {
            ctx.fillText(formatTime(t), x, 14);
        }
    }
    ctx.stroke();
}

function formatTime(seconds) {
    const whole = Math.max(0, Math.round(seconds));
    const minutes = Math.floor(whole / 60);
    const rest = whole % 60;
    return minutes + ":" + String(rest).padStart(2, "0");
}

const templateKey = "scanlink.protocol-templates";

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

export function loadProtocolTemplates() {
    return localStorage.getItem(templateKey) || "";
}

export function saveProtocolTemplates(json) {
    localStorage.setItem(templateKey, json);
}
