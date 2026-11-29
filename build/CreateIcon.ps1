# Original 32 px document/magnifier artwork; writes only this project's icon.
$iconPath = Join-Path $PSScriptRoot '../DosyaAra.App/Assets/DosyaAra.ico'
New-Item -ItemType Directory -Force (Split-Path $iconPath) | Out-Null
$iconStream = [IO.File]::Create([IO.Path]::GetFullPath($iconPath))
$iconWriter = [IO.BinaryWriter]::new($iconStream)
try {
    $iconWriter.Write([UInt16]0); $iconWriter.Write([UInt16]1); $iconWriter.Write([UInt16]1)
    $iconWriter.Write([byte]32); $iconWriter.Write([byte]32); $iconWriter.Write([byte]0); $iconWriter.Write([byte]0)
    $iconWriter.Write([UInt16]1); $iconWriter.Write([UInt16]32); $iconWriter.Write([UInt32]4264); $iconWriter.Write([UInt32]22)
    $iconWriter.Write([UInt32]40); $iconWriter.Write([Int32]32); $iconWriter.Write([Int32]64); $iconWriter.Write([UInt16]1); $iconWriter.Write([UInt16]32)
    $iconWriter.Write([UInt32]0); $iconWriter.Write([UInt32]4224)
    foreach ($unused in 1..4) { $iconWriter.Write([Int32]0) }
    for ($pixelY = 31; $pixelY -ge 0; $pixelY--) {
        for ($pixelX = 0; $pixelX -lt 32; $pixelX++) {
            $pixel = @(0,0,0,0)
            if ($pixelX -ge 4 -and $pixelX -le 22 -and $pixelY -ge 2 -and $pixelY -le 27) {
                $pixel = @(250,241,236,255)
                if ($pixelX -eq 4 -or $pixelX -eq 22 -or $pixelY -eq 2 -or $pixelY -eq 27) { $pixel = @(80,54,35,255) }
                if ($pixelX -ge 17 -and $pixelY -le 7) { $pixel = @(220,200,170,255) }
            }
            $radiusSquared = ($pixelX-20)*($pixelX-20)+($pixelY-19)*($pixelY-19)
            if ($radiusSquared -le 49) { $pixel = @(220,182,143,255) }
            if ($radiusSquared -ge 25 -and $radiusSquared -le 49) { $pixel = @(80,54,35,255) }
            if ($pixelX -ge 24 -and $pixelY -ge 23 -and [Math]::Abs(($pixelX-24)-($pixelY-23)) -le 1) { $pixel = @(101,170,216,255) }
            foreach ($channel in $pixel) { $iconWriter.Write([byte]$channel) }
        }
    }
    $iconWriter.Write([byte[]]::new(128))
}
finally { $iconWriter.Dispose(); $iconStream.Dispose() }
