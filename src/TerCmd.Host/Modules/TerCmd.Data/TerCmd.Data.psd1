@{
    RootModule        = 'TerCmd.Data.psm1'
    ModuleVersion     = '0.1.0'
    GUID              = '5d7e9f1a-4b6c-4d8e-9f0a-2b3c4d5e6f70'
    Author            = 'TerCmd'
    Description       = 'TerCmd 内置结构化数据处理（jq / Miller）'
    PowerShellVersion = '7.0'
    FunctionsToExport = @(
        'json-query'
        'data-filter'
        'data-stats'
    )
}
