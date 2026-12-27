@{
    RootModule        = 'TerCmd.Photo.psm1'
    ModuleVersion     = '0.1.0'
    GUID              = '3b5c7d9e-2f4a-4b6c-9d8e-0f1a2b3c4d50'
    Author            = 'TerCmd'
    Description       = 'TerCmd 内置照片整理与 EXIF 工具（ExifTool）'
    PowerShellVersion = '7.0'
    FunctionsToExport = @(
        'photo-info'
        'photo-rename'
        'photo-organize'
        'exif-set'
    )
}
