let observer = null;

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
