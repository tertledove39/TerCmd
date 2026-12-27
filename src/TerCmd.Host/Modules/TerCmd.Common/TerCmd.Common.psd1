@{
    RootModule        = 'TerCmd.Common.psm1'
    ModuleVersion     = '0.1.0'
    GUID              = '7c1d2f4a-8b6e-4a3d-9f2c-5e7a1b3d4c60'
    Author            = 'TerCmd'
    Description       = 'TerCmd 内置模块共享助手（内部使用：__tc-*）'
    PowerShellVersion = '7.0'
    FunctionsToExport = @(
        '__tc-tool'
        '__tc-has'
        '__tc-items'
        '__tc-outdir'
        '__tc-unique'
        '__tc-size'
        '__tc-time'
    )
}
