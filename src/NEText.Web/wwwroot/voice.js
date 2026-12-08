let recorder = null;
let chunks = [];
let startedAt = 0;
let recording = null;

export async function start() {
    cancel();
    const stream = await navigator.mediaDevices.getUserMedia({ audio: true });
    const mimeType = ['audio/webm;codecs=opus', 'audio/ogg;codecs=opus', 'audio/mp4']
        .find(type => MediaRecorder.isTypeSupported(type));
    recorder = new MediaRecorder(stream, mimeType ? { mimeType } : undefined);
    chunks = [];
    recorder.ondataavailable = e => {
        if (e.data.size > 0) {
            chunks.push(e.data);
        }
    };
    recorder.start();
    startedAt = performance.now();
}

export function stop() {
    return new Promise((resolve, reject) => {
        const current = recorder;
        recorder = null;
        if (!current) {
            reject(new Error('Nothing is being recorded.'));
            return;
        }
        current.onstop = () => {
            current.stream.getTracks().forEach(track => track.stop());
            recording = new Blob(chunks, { type: current.mimeType });
            chunks = [];
            resolve(Math.round(performance.now() - startedAt));
        };
        current.stop();
    });
}

export function takeRecording() {
    const result = recording;
    recording = null;
    return result;
}

export function cancel() {
    const current = recorder;
    recorder = null;
    chunks = [];
    recording = null;
    if (current) {
        current.onstop = null;
        current.ondataavailable = null;
        if (current.state !== 'inactive') {
            current.stop();
        }
        current.stream.getTracks().forEach(track => track.stop());
    }
}
