@{
    RootModule        = 'TerCmd.Search.psm1'
    ModuleVersion     = '0.1.0'
    GUID              = '7f9a1b3c-6d8e-4f0a-9b2c-4d5e6f708190'
    Author            = 'TerCmd'
    Description       = 'TerCmd 内置快速检索（ripgrep / fd）'
    PowerShellVersion = '7.0'
    FunctionsToExport = @(
        'text-search'
        'file-search'
    )
}
