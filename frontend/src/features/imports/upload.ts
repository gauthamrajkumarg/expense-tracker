export async function encodeStatement(file: Blob): Promise<string> {
  if (!file.size) throw new Error("Choose a statement that is not empty.");
  if (file.size > 2 * 1024 * 1024)
    throw new Error("Statements must be 2 MiB or smaller.");
  // Read bytes rather than decoding/re-encoding text. FileReader also works in
  // browsers whose Blob implementation does not expose arrayBuffer.
  const buffer = await new Promise<ArrayBuffer>((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(reader.result as ArrayBuffer);
    reader.onerror = () => reject(new Error("Could not read this statement."));
    reader.readAsArrayBuffer(file);
  });
  const bytes = new Uint8Array(buffer);
  let binary = "";
  for (let start = 0; start < bytes.length; start += 8192)
    binary += String.fromCharCode(...bytes.subarray(start, start + 8192));
  return btoa(binary);
}
