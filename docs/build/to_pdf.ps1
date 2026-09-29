# PowerPoint (COM) で pptx を PDF に変換し、確認用に各ページを PNG にする
param([string]$Pptx, [string]$Pdf, [string]$PngDir)
$ErrorActionPreference = 'Stop'
$app = New-Object -ComObject PowerPoint.Application
try {
    $pres = $app.Presentations.Open($Pptx, $true, $false, $false)  # 読み取り専用・ウィンドウなし
    $pres.SaveAs($Pdf, 32)                                           # 32 = ppSaveAsPDF
    $pres.Close()
} finally {
    $app.Quit()
    [System.Runtime.InteropServices.Marshal]::ReleaseComObject($app) | Out-Null
}
if ($PngDir) {
    New-Item -ItemType Directory -Force $PngDir | Out-Null
    python -c "import pymupdf,sys,os; d=pymupdf.open(sys.argv[1]); [p.get_pixmap(dpi=80).save(os.path.join(sys.argv[2], f'p{i+1:02d}.png')) for i,p in enumerate(d)]; print('pages', len(d))" $Pdf $PngDir
}
