@{
    RootModule        = 'TerCmd.Net.psm1'
    ModuleVersion     = '0.1.0'
    GUID              = '6e8f0a2b-5c7d-4e9f-8a1b-3c4d5e6f7080'
    Author            = 'TerCmd'
    Description       = 'TerCmd 内置下载（aria2c / yt-dlp）'
    PowerShellVersion = '7.0'
    FunctionsToExport = @(
        'net-download'
        'media-download'
    )
}
