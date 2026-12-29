BeforeAll {
    Import-Module "$PSScriptRoot/../publish/httpunitPS" -Force
}

Describe 'IPMap' {
    It 'Returns an IP address unchanged' {
        [HttpUnitPS.IPMap]::new().Expand('10.1.2.3') | Should -Be '10.1.2.3'
        [HttpUnitPS.IPMap]::new().Expand('2001:DB8::1') | Should -Be '2001:db8::1'
    }

    It 'Returns * unchanged even when a rule matches it' {
        [HttpUnitPS.IPMap]::new(@{ '.*' = '10.0.0.1' }).Expand('*') | Should -Be '*'
    }

    It 'Expands nested rules, sums and multiple replacements' {
        $map = [HttpUnitPS.IPMap]::new(@{
                'BASEIP'  = @('87.65.43.')
                '^(\d+)$' = @('*', 'BASEIP$1', 'BASEIP($1+64)')
            })
        $map.Expand('16') | Should -Be @('*', '87.65.43.16', '87.65.43.80')
    }

    It 'Supports ${1} group references' {
        [HttpUnitPS.IPMap]::new(@{ '^(\d+)INT$' = '10.0.${1}.1' }).Expand('7INT') | Should -Be '10.0.7.1'
    }

    It 'Uses the first matching rule in key order' {
        $map = [HttpUnitPS.IPMap]::new(@{ '^web' = '10.0.0.2'; '^w.*' = '10.0.0.1' })
        $map.Expand('web') | Should -Be '10.0.0.1'
    }

    It 'Rejects <address>' -ForEach @(
        @{ address = 'nope' }
        @{ address = '16' }
        @{ address = '1.2.3.400' }
        @{ address = '' }
    ) {
        { [HttpUnitPS.IPMap]::new(@{ 'BASEIP' = '10.0.0.' }).Expand($address) } | Should -Throw '*is not a valid IPAddress*'
    }

    It 'Rejects an invalid pattern' {
        { [HttpUnitPS.IPMap]::new(@{ '(' = '10.0.0.1' }).Expand('a') } | Should -Throw '*Invalid IP map pattern*'
    }

    It 'Stops rules that never settle (<name>)' -ForEach @(
        @{ name = 'growing list'; rules = @{ 'a' = @('ab', 'ac') } }
        @{ name = 'single address'; rules = @{ '^a' = 'ba'; '^b' = 'ab' } }
    ) {
        { [HttpUnitPS.IPMap]::new($rules).Expand('a') } | Should -Throw '*Address limit reached*'
    }
}

AfterAll {
    Remove-Module httpunitPS
}
