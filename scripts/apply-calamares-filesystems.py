#!/usr/bin/env python3
"""Add an actual Calamares filesystem-configuration regression to pinned source."""
import argparse
import hashlib
import json
import os
from pathlib import Path

PARTITION_TEST = 'src/modules/partition/tests/ConfigTests.cpp'
EXPECTED_TEST = '3bda08fb86dd90aeb0c99f182abd192488b45165a5bf52a521b8568887f1bcb2'


def apply(source):
    test = source / PARTITION_TEST
    original = test.read_bytes()
    if hashlib.sha256(original).hexdigest() != EXPECTED_TEST:
        raise ValueError('Pinned Calamares configuration regression input changed')
    text = original.decode()
    declaration = '    void testEmptyConfig();'
    if text.count(declaration) != 1 or text.count('QTEST_GUILESS_MAIN( ConfigTests )') != 1:
        raise ValueError('Unexpected Calamares test structure')
    text = text.replace(declaration, declaration + '\n    void testShoalFilesystemNames();')
    function = '''
void
ConfigTests::testShoalFilesystemNames()
{
    FileSystem::Type type = FileSystem::Unknown;
    const auto canonical = PartUtils::canonicalFilesystemName( QStringLiteral( "btrfs" ), &type );
    qInfo() << "SHOAL_BTRFS_CANONICAL" << canonical << "TYPE" << static_cast<int>( type );
    QCOMPARE( type, FileSystem::Btrfs );
    QCOMPARE( canonical, QStringLiteral( "btrfs" ) );
    QCOMPARE( PartUtils::canonicalFilesystemName( QStringLiteral( "Btrfs" ), &type ), QStringLiteral( "btrfs" ) );
    QCOMPARE( type, FileSystem::Btrfs );
    QCOMPARE( PartUtils::canonicalFilesystemName( QStringLiteral( "fat32" ), &type ), QStringLiteral( "fat32" ) );
    QCOMPARE( type, FileSystem::Fat32 );
    Config config( nullptr );
    QVariantMap values;
    values.insert( QStringLiteral( "defaultFileSystemType" ), QStringLiteral( "btrfs" ) );
    values.insert( QStringLiteral( "availableFileSystemTypes" ), QStringList { QStringLiteral( "btrfs" ) } );
    config.setConfigurationMap( values );
    QCOMPARE( config.eraseFsTypes(), QStringList { QStringLiteral( "btrfs" ) } );
    QCOMPARE( config.eraseFsType(), QStringLiteral( "btrfs" ) );
}

'''
    test.write_text(text.replace('QTEST_GUILESS_MAIN( ConfigTests )', function + 'QTEST_GUILESS_MAIN( ConfigTests )'))
    return {'regressionSource': PARTITION_TEST, 'originalSha256': EXPECTED_TEST,
            'patchedSha256': hashlib.sha256(test.read_bytes()).hexdigest(), 'filesystemFixApplied': False}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('source')
    args = parser.parse_args()
    source = Path(args.source).resolve(strict=True)
    if (source != Path('/work/build/calamares-runtime/source') or os.geteuid() != 0 or
            os.environ.get('SHOAL_EPHEMERAL_BUILDER') != 'yes' or not Path('/.dockerenv').is_file()):
        raise ValueError('Only the fresh disposable installer source stage is supported')
    result = apply(source)
    (source / 'SHOAL-FILESYSTEM-OVERLAY.json').write_text(json.dumps(result, indent=2) + '\n')


if __name__ == '__main__':
    main()
