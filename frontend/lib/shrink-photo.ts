/** Longest side in pixels. The server saves profile photos at 256. */
const MAX_SIDE = 1024;

/** The host refuses larger requests before they reach the server. */
const MAX_BYTES = 4_000_000;

export function fitInside(width: number, height: number, max = MAX_SIDE) {
  const scale = Math.min(1, max / Math.max(width, height));
  return {
    width: Math.max(1, Math.round(width * scale)),
    height: Math.max(1, Math.round(height * scale)),
  };
}

/** Makes a photo small before the upload, so large phone photos work and use less data. */
export async function shrinkPhoto(file: File): Promise<File> {
  try {
    const picture = await createImageBitmap(file);
    const { width, height } = fitInside(picture.width, picture.height);
    const canvas = document.createElement("canvas");
    canvas.width = width;
    canvas.height = height;

    const context = canvas.getContext("2d")!;
    context.fillStyle = "white"; // JPEG has no transparency
    context.fillRect(0, 0, width, height);
    context.drawImage(picture, 0, 0, width, height);
    picture.close();

    const blob = await new Promise<Blob | null>((resolve) =>
      canvas.toBlob(resolve, "image/jpeg", 0.9)
    );
    if (!blob) throw new Error("No picture");
    return new File([blob], "photo.jpg", { type: "image/jpeg" });
  } catch {
    // The browser can't read it. The server explains which types work, unless the file is too large to send.
    if (file.size <= MAX_BYTES) return file;
    throw new Error("This photo is too large. Choose one smaller than 4 MB.");
  }
}
