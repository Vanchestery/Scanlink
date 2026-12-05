const chunkBytes = 8 * 1024 * 1024;
const retries = 5;

export function describe(input) {
    const file = input && input.files && input.files[0];
    return file ? { name: file.name, size: file.size } : null;
}

export function clear(input) {
    if (input) {
        input.value = "";
    }
}

export async function send(input, studyId, dotnet) {
    const file = input && input.files && input.files[0];
    if (!file) {
        return "empty";
    }

    const base = `api/studies/${encodeURIComponent(studyId)}/video`;
    const started = await call(() => fetch(base, {
        method: "POST",
        credentials: "same-origin",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ name: file.name, total: file.size }),
    }));
    if (!started.ok) {
        return await errorOf(started.response);
    }

    let received = started.body.received || 0;
    await dotnet.invokeMethodAsync("OnVideoProgress", received, file.size);
    while (received < file.size) {
        const end = Math.min(received + chunkBytes, file.size);
        const offset = received;
        const sent = await call(() => fetch(`${base}?offset=${offset}`, {
            method: "PUT",
            credentials: "same-origin",
            headers: { "Content-Type": "application/octet-stream" },
            body: file.slice(offset, end),
        }));
        if (sent.ok || (sent.response && sent.response.status === 409 && sent.body)) {
            received = sent.body.received;
            await dotnet.invokeMethodAsync("OnVideoProgress", received, file.size);
            if (sent.body.done) {
                return null;
            }
            continue;
        }

        return await errorOf(sent.response);
    }

    return null;
}

async function call(request) {
    for (let attempt = 0; ; attempt++) {
        try {
            const response = await request();
            let body = null;
            if (response.headers.get("content-type")?.includes("json")) {
                body = await response.clone().json();
            }

            if (response.ok || response.status < 500 || attempt >= retries) {
                return { ok: response.ok, response, body };
            }
        } catch {
            if (attempt >= retries) {
                return { ok: false, response: null, body: null };
            }
        }

        await new Promise(resolve => setTimeout(resolve, 2000 * (attempt + 1)));
    }
}

async function errorOf(response) {
    if (!response) {
        return "offline";
    }

    try {
        const body = await response.json();
        return body && body.error ? body.error : "failed";
    } catch {
        return "failed";
    }
}
