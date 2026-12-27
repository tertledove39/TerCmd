@{
    RootModule        = 'TerCmd.Text.psm1'
    ModuleVersion     = '0.1.0'
    GUID              = '8a1b2c3d-7e9f-4a0b-8c1d-5e6f708192a3'
    Author            = 'TerCmd'
    Description       = 'TerCmd 内置文本与 Markdown 阅读/创建（read / edit）'
    PowerShellVersion = '7.0'
    FunctionsToExport = @(
        'read'
        'edit'
    )
}
