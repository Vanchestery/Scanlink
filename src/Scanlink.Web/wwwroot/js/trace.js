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

export function scrollbar(element) {
    return Math.max(0, element.offsetWidth - element.clientWidth);
}

export function padRight(element, px) {
    element.style.paddingRight = px + "px";
}

export function capture(element, pointerId) {
    element.setPointerCapture(pointerId);
}

export function printPage() {
    window.print();
}

export function draw(canvas, frame) {
    const dpr = window.devicePixelRatio || 1;
    const width = Math.max(1, canvas.parentElement.clientWidth);
    const pitch = frame.pitchPx;
    const channels = frame.channels;
    const height = Math.max(pitch, channels.length * pitch);

    canvas.style.width = width + "px";
    canvas.style.height = height + "px";
    canvas.width = Math.floor(width * dpr);
    canvas.height = Math.floor(height * dpr);

    const ctx = canvas.getContext("2d");
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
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

    const pxPerUv = frame.pxPerMm / frame.uvPerMm;
    channels.forEach((channel, index) => {
        const baseline = index * pitch + pitch / 2;
        ctx.strokeStyle = "#e7dcc0";
        ctx.beginPath();
        ctx.moveTo(0, baseline + 0.5);
        ctx.lineTo(width, baseline + 0.5);
        ctx.stroke();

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
    });

    const mark = frame.mark;
    if (!mark) {
        return;
    }

    const x0 = ((mark.startSeconds - frame.startSeconds) / seconds) * width;
    const x1 = ((mark.endSeconds - frame.startSeconds) / seconds) * width;
    const left = Math.min(x0, x1);
    const box = Math.max(Math.abs(x1 - x0), 1);
    const top = mark.channel * pitch;
    ctx.save();
    ctx.strokeStyle = "#9a3412";
    ctx.lineWidth = 1;
    ctx.setLineDash([3, 3]);
    ctx.strokeRect(left + 0.5, top + 2.5, box, pitch - 4);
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
