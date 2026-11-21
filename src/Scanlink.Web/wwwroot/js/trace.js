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

export function capture(element, pointerId) {
    element.setPointerCapture(pointerId);
}

export function draw(canvas, frame) {
    const dpr = window.devicePixelRatio || 1;
    const width = Math.max(1, canvas.parentElement.clientWidth);
    const pitch = frame.pitchPx;
    const ruler = frame.rulerPx;
    const channels = frame.channels;
    const height = ruler + Math.max(pitch, channels.length * pitch);

    canvas.style.width = width + "px";
    canvas.style.height = height + "px";
    canvas.width = Math.floor(width * dpr);
    canvas.height = Math.floor(height * dpr);

    const ctx = canvas.getContext("2d");
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    ctx.clearRect(0, 0, width, height);
    ctx.fillStyle = "#fbfbfc";
    ctx.fillRect(0, ruler, width, height - ruler);

    const seconds = frame.visibleSeconds;
    const step = seconds > 40 ? 5 : 1;
    ctx.strokeStyle = "#e7edf3";
    ctx.lineWidth = 1;
    ctx.beginPath();
    for (let t = Math.ceil(frame.startSeconds / step) * step; t <= frame.startSeconds + seconds + 1e-6; t += step) {
        const x = ((t - frame.startSeconds) / seconds) * width;
        if (x < 0 || x > width) {
            continue;
        }
        ctx.moveTo(Math.round(x) + 0.5, ruler);
        ctx.lineTo(Math.round(x) + 0.5, height);
    }
    ctx.stroke();

    ctx.font = "11px Segoe UI, sans-serif";
    ctx.fillStyle = "#667085";
    ctx.textAlign = "center";
    ctx.textBaseline = "middle";
    for (let t = Math.ceil(frame.startSeconds / step) * step; t <= frame.startSeconds + seconds + 1e-6; t += step) {
        const x = ((t - frame.startSeconds) / seconds) * width;
        if (x < 16 || x > width - 16) {
            continue;
        }
        ctx.fillText(formatTime(t), x, ruler / 2);
    }

    const pxPerUv = frame.pxPerMm / frame.uvPerMm;
    channels.forEach((channel, index) => {
        const baseline = ruler + index * pitch + pitch / 2;
        ctx.strokeStyle = "#e1e8f0";
        ctx.beginPath();
        ctx.moveTo(0, baseline + 0.5);
        ctx.lineTo(width, baseline + 0.5);
        ctx.stroke();

        const lower = channel.lower;
        const upper = channel.upper;
        ctx.beginPath();
        ctx.strokeStyle = "#1c2430";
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
}

function formatTime(seconds) {
    const whole = Math.max(0, Math.round(seconds));
    const minutes = Math.floor(whole / 60);
    const rest = whole % 60;
    return minutes + ":" + String(rest).padStart(2, "0");
}
