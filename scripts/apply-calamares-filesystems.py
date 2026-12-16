#!/usr/bin/env python3
"""Add an actual Calamares filesystem-configuration regression to pinned source."""
import argparse
import hashlib
import json
import os
from pathlib import Path

PARTITION_TEST = 'src/modules/partition/tests/ConfigTests.cpp'
EXPECTED_TEST = '3bda08fb86dd90aeb0c99f182abd192488b45165a5bf52a521b8568887f1bcb2'
PARTITION_UTILS = 'src/modules/partition/core/PartUtils.cpp'
EXPECTED_UTILS = '2f1e9c507fca1db430b1d37db76a729ca3e8553591b7220f09cf7b228c9231c6'
SHARED_FILESYSTEM = 'src/libcalamares/partition/FileSystem.cpp'
# Exact LF bytes in the pinned Git blob and retained source archive.
EXPECTED_SHARED = '133a3754055706c85d5a919502c82335da1175bc2d9f6619b174dc09024319be'


def apply_shared_identifier_fix(source):
    file = source / SHARED_FILESYSTEM
    original = file.read_bytes()
    if hashlib.sha256(original).hexdigest() != EXPECTED_SHARED:
        raise ValueError('Pinned shared filesystem identifier implementation changed')
    text = original.decode()
    before = '        return FileSystem::nameForType( t, { QStringLiteral( "C" ) } );'
    after = '''#if WITH_KPMcore >= 0x261200
        return FileSystem::untranslatedNameForType( t );
#else
        return FileSystem::nameForType( t, { QStringLiteral( "C" ) } );
#endif'''
    if text.count(before) != 1:
        raise ValueError('Shared filesystem name patch anchor changed')
    # libcalamares links calapmcore, which provides WITH_KPMcore as an
    # interface compile definition, as it does for the partition module.
    file.write_text(text.replace(before, after))
    return {'source': SHARED_FILESYSTEM, 'originalSha256': EXPECTED_SHARED,
            'patchedSha256': hashlib.sha256(file.read_bytes()).hexdigest()}


def apply_filesystem_fix(source):
    file = source / PARTITION_UTILS
    original = file.read_bytes()
    if hashlib.sha256(original).hexdigest() != EXPECTED_UTILS:
        raise ValueError('Pinned Calamares filesystem implementation changed')
    text = original.decode()
    marker = 'QString\ncanonicalFilesystemName( const QString& fsName, FileSystem::Type* fsType )'
    helpers = '''// Configuration uses stable filesystem identifiers, not translated UI labels.
static FileSystem::Type
configurationFilesystemType( const QString& name )
{
#if WITH_KPMcore >= 0x261200
    return FileSystem::typeForUntranslatedName( name );
#else
    return FileSystem::typeForName( name, QStringList { QStringLiteral( "C" ) } );
#endif
}

static QString
configurationFilesystemName( FileSystem::Type type )
{
#if WITH_KPMcore >= 0x261200
    return FileSystem::untranslatedNameForType( type );
#else
    return FileSystem::nameForType( type, QStringList { QStringLiteral( "C" ) } );
#endif
}

'''
    replacements = {
        marker: helpers + marker,
        '    QStringList fsLanguage { QLatin1String( "C" ) };  // Required language list to turn off localization\n': '',
        'FileSystem::typeForName( fsName, fsLanguage )': 'configurationFilesystemType( fsName )',
        'FileSystem::nameForType( t, fsLanguage )': 'configurationFilesystemName( t )',
        '                *fsType = t;': '                type = t;',
    }
    for before, after in replacements.items():
        expected = 3 if before == 'FileSystem::nameForType( t, fsLanguage )' else 1
        if text.count(before) != expected:
            raise ValueError('Calamares filesystem patch anchor changed: ' + before)
        text = text.replace(before, after)
    file.write_text(text)
    return {'source': PARTITION_UTILS, 'originalSha256': EXPECTED_UTILS,
            'patchedSha256': hashlib.sha256(file.read_bytes()).hexdigest()}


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
    text = text.replace('#include "Config.h"', '#include "Config.h"\n#include "partition/FileSystem.h"')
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
    // This is the shared identifier exported to fstab and bootloader jobs,
    // independently of the partition configuration's canonical name.
    const auto machineName = Calamares::Partition::untranslatedFS( FileSystem::Btrfs );
    qInfo() << "SHOAL_BTRFS_MACHINE_NAME" << machineName;
    QCOMPARE( machineName, QStringLiteral( "btrfs" ) );
    QCOMPARE( Calamares::Partition::untranslatedFS( FileSystem::Fat32 ), QStringLiteral( "fat32" ) );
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
    parser.add_argument('--fix-filesystems', action='store_true')
    args = parser.parse_args()
    source = Path(args.source).resolve(strict=True)
    if (source != Path('/work/build/calamares-runtime/source') or os.geteuid() != 0 or
            os.environ.get('SHOAL_EPHEMERAL_BUILDER') != 'yes' or not Path('/.dockerenv').is_file()):
        raise ValueError('Only the fresh disposable installer source stage is supported')
    result = apply(source)
    if args.fix_filesystems:
        result['implementation'] = apply_filesystem_fix(source)
        result['sharedIdentifier'] = apply_shared_identifier_fix(source)
        result['filesystemFixApplied'] = True
    (source / 'SHOAL-FILESYSTEM-OVERLAY.json').write_text(json.dumps(result, indent=2) + '\n')


if __name__ == '__main__':
    main()
