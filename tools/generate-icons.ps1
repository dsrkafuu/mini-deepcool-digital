param(
  [string]$OutputPath = (Join-Path $PSScriptRoot '../src/MiniDeepCoolDigital/Assets/DeepCool.ico')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-IconFrame {
  param([System.Drawing.Image]$Source, [int]$Size)

  $bitmap = [System.Drawing.Bitmap]::new($Size, $Size)
  $stream = [System.IO.MemoryStream]::new()
  try {
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
      $graphics.InterpolationMode = 'HighQualityBicubic'
      $graphics.PixelOffsetMode = 'HighQuality'
      $graphics.DrawImage($Source, 0, 0, $Size, $Size)
    }
    finally { $graphics.Dispose() }
    $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
    return ,$stream.ToArray()
  }
  finally {
    $stream.Dispose()
    $bitmap.Dispose()
  }
}

$source = [System.Drawing.Image]::FromFile((Join-Path $PSScriptRoot '../assets/DeepCool-original.png'))
try {
  $frames = foreach ($size in 16, 20, 24, 32, 40, 48, 64, 96, 128, 256) {
    [pscustomobject]@{ Size = $size; Bytes = New-IconFrame $source $size }
  }
}
finally { $source.Dispose() }

$buffer = [System.IO.MemoryStream]::new()
$writer = [System.IO.BinaryWriter]::new($buffer)
try {
  $writer.Write([uint16]0)
  $writer.Write([uint16]1)
  $writer.Write([uint16]$frames.Count)

  # ICO directory entries are 16 bytes each. A zero dimension encodes 256 pixels.
  $offset = 6 + 16 * $frames.Count
  foreach ($frame in $frames) {
    $dimension = [byte]($frame.Size % 256)
    $writer.Write($dimension)
    $writer.Write($dimension)
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]32)
    $writer.Write([uint32]$frame.Bytes.Length)
    $writer.Write([uint32]$offset)
    $offset += $frame.Bytes.Length
  }
  foreach ($frame in $frames) { $writer.Write($frame.Bytes) }
  [System.IO.File]::WriteAllBytes($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath), $buffer.ToArray())
}
finally { $writer.Dispose() }
