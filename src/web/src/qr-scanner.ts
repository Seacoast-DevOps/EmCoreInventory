export async function createBrowserQrScanner(
  video: HTMLVideoElement,
  onScan: (value: string) => void,
) {
  const { default: QrScanner } = await import("qr-scanner");
  return new QrScanner(video, (result) => onScan(result.data), {
    returnDetailedScanResult: true,
    preferredCamera: "environment",
    maxScansPerSecond: 5,
  });
}

export async function scanQrImage(file: File): Promise<string> {
  if (file.size > 15 * 1024 * 1024) {
    throw new Error("Choose a QR image smaller than 15 MB.");
  }
  const { default: QrScanner } = await import("qr-scanner");
  const result = await QrScanner.scanImage(file, {
    returnDetailedScanResult: true,
  });
  return result.data;
}

export async function scanNativeQrCode(): Promise<string | null> {
  const {
    CapacitorBarcodeScanner,
    CapacitorBarcodeScannerCameraDirection,
    CapacitorBarcodeScannerTypeHint,
  } = await import("@capacitor/barcode-scanner");

  try {
    const result = await CapacitorBarcodeScanner.scanBarcode({
      hint: CapacitorBarcodeScannerTypeHint.QR_CODE,
      cameraDirection: CapacitorBarcodeScannerCameraDirection.BACK,
      scanInstructions: "Center the EMCore vial QR code in the frame.",
    });
    return result.ScanResult;
  } catch (error) {
    if (
      error &&
      typeof error === "object" &&
      "code" in error &&
      error.code === "OS-PLUG-BARC-0006"
    ) {
      return null;
    }
    throw error;
  }
}
