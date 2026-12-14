import { useCallback, useEffect, useRef, useState } from "react";
import { Camera, RefreshCcw, Upload } from "lucide-react";
import { Button } from "./ui/Button";

const MAX_SIDE = 720; // keeps the upload well under the API's 5 MB limit

/** Draws a video frame or an image onto a canvas, scaled down, and returns a JPEG data URL. */
function toJpeg(source: CanvasImageSource, width: number, height: number, mirror: boolean): string {
  const scale = Math.min(1, MAX_SIDE / Math.max(width, height));
  const canvas = document.createElement("canvas");
  canvas.width = Math.round(width * scale);
  canvas.height = Math.round(height * scale);
  const ctx = canvas.getContext("2d")!;
  if (mirror) { ctx.translate(canvas.width, 0); ctx.scale(-1, 1); }
  ctx.drawImage(source, 0, 0, canvas.width, canvas.height);
  return canvas.toDataURL("image/jpeg", 0.9);
}

/**
 * Live selfie for the liveness check. Uses the front camera; if the camera isn't available
 * (no permission, desktop without a webcam) the user can upload a photo instead.
 */
export function SelfieCapture({ value, onChange }: { value: string | null; onChange: (dataUrl: string | null) => void }) {
  const video = useRef<HTMLVideoElement>(null);
  const stream = useRef<MediaStream | null>(null);
  const [cameraState, setCameraState] = useState<"idle" | "starting" | "live" | "unavailable">("idle");

  const stop = useCallback(() => {
    stream.current?.getTracks().forEach((t) => t.stop());
    stream.current = null;
  }, []);

  useEffect(() => stop, [stop]);

  async function start() {
    setCameraState("starting");
    try {
      const s = await navigator.mediaDevices.getUserMedia({ video: { facingMode: "user", width: { ideal: 1280 }, height: { ideal: 720 } }, audio: false });
      stream.current = s;
      setCameraState("live");
      requestAnimationFrame(() => {
        if (video.current) { video.current.srcObject = s; void video.current.play(); }
      });
    } catch {
      setCameraState("unavailable");
    }
  }

  function capture() {
    const v = video.current;
    if (!v || !v.videoWidth) return;
    onChange(toJpeg(v, v.videoWidth, v.videoHeight, true));
    stop();
    setCameraState("idle");
  }

  function upload(file: File | undefined) {
    if (!file) return;
    const img = new Image();
    const url = URL.createObjectURL(file);
    img.onload = () => { onChange(toJpeg(img, img.naturalWidth, img.naturalHeight, false)); URL.revokeObjectURL(url); };
    img.src = url;
  }

  return (
    <div className="rounded-2xl border border-dashed border-gray-300 bg-gray-50 p-4">
      <div className="mx-auto flex aspect-[4/3] max-w-sm items-center justify-center overflow-hidden rounded-xl bg-gray-900">
        {value ? (
          <img src={value} alt="Your selfie" className="h-full w-full object-cover" />
        ) : cameraState === "live" ? (
          <video ref={video} playsInline muted className="h-full w-full -scale-x-100 object-cover" aria-label="Camera preview" />
        ) : (
          <div className="px-6 text-center text-sm text-gray-300">
            <Camera className="mx-auto mb-2 size-8" aria-hidden />
            {cameraState === "unavailable" ? "We couldn't open your camera. You can upload a clear photo of your face instead." : "Take a clear selfie. Face the camera in good light, without glasses or a hat."}
          </div>
        )}
      </div>

      <div className="mt-4 flex flex-wrap justify-center gap-3">
        {value ? (
          <Button variant="secondary" icon={<RefreshCcw className="size-4" />} onClick={() => { onChange(null); void start(); }}>Retake</Button>
        ) : cameraState === "live" ? (
          <Button icon={<Camera className="size-4" />} onClick={capture}>Take selfie</Button>
        ) : (
          <Button icon={<Camera className="size-4" />} loading={cameraState === "starting"} onClick={start}>Open camera</Button>
        )}
        <label className="inline-flex h-11 cursor-pointer items-center gap-2 rounded-xl border border-line bg-white px-4 text-sm font-medium hover:bg-gray-50 focus-within:ring-2 focus-within:ring-brand-400">
          <Upload className="size-4" aria-hidden /> Upload photo
          <input type="file" accept="image/jpeg,image/png" className="sr-only" onChange={(e) => upload(e.target.files?.[0])} />
        </label>
      </div>
    </div>
  );
}
