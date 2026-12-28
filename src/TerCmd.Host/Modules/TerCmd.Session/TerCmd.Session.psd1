@{
    RootModule        = 'TerCmd.Session.psm1'
    ModuleVersion     = '0.1.0'
    GUID              = '1f8a6a2e-9c3b-4f5e-a1d2-7b6c4e9f0a31'
    Author            = 'TerCmd'
    Description       = 'TerCmd 会话环境工具：tools 探测、reload-path'
    PowerShellVersion = '7.0'
    FunctionsToExport = @(
        'tools'
        'reload-path'
        'term'
        'vim'
        'vi'
        'nvim'
        'notepad'
        'gvim'
    )
}
