import { afterEach, expect, it, vi } from "vitest";
import { fitInside, shrinkPhoto } from "./shrink-photo";

afterEach(() => vi.unstubAllGlobals());

it("makes large photos smaller and keeps their shape", () => {
  expect(fitInside(4000, 3000)).toEqual({ width: 1024, height: 768 });
  expect(fitInside(3000, 4000)).toEqual({ width: 768, height: 1024 });
  expect(fitInside(300, 200)).toEqual({ width: 300, height: 200 });
  expect(fitInside(20000, 1)).toEqual({ width: 1024, height: 1 });
});

it("never sends a file that the host would refuse", async () => {
  vi.stubGlobal("createImageBitmap", () => Promise.reject(new Error("unknown type")));
  const small = new File(["x"], "a.heic");
  const large = new File([new Uint8Array(4_600_000)], "a.heic");

  expect(await shrinkPhoto(small)).toBe(small);
  await expect(shrinkPhoto(large)).rejects.toThrow("too large");
});
