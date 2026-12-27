@{
    RootModule        = 'TerCmd.Media.psm1'
    ModuleVersion     = '0.1.0'
    GUID              = '2a4f6b8c-1d3e-4a5f-8b7c-9d0e1f2a3b40'
    Author            = 'TerCmd'
    Description       = 'TerCmd 内置音视频批处理（FFmpeg / ffprobe）'
    PowerShellVersion = '7.0'
    FunctionsToExport = @(
        'media-info'
        'media-convert'
        'media-compress'
        'media-audio'
        'media-clip'
        'media-gif'
        'media-frame'
    )
}
