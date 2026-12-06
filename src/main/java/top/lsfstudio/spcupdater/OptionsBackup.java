package top.lsfstudio.spcupdater;

import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.StandardCopyOption;

/**
 * 客户端更新期间保护 options.txt。
 *
 * <p>更新前把客户端根目录的 options.txt 复制到 Manager 的 AppData 备份目录，
 * 更新流程返回（包括失败）或下次 Manager 启动时覆盖回原文件。
 * 备份目录不在客户端工作区内，不会被 git clean 删除。</p>
 */
public final class OptionsBackup {
    private static final String BACKUP_NAME = "options.txt";
    private static final String PATH_NAME = "options.path";

    private OptionsBackup() {
    }

    private static Path backupDir() {
        String local = System.getenv("LOCALAPPDATA");
        if (local != null && !local.isBlank()) {
            return Path.of(local, "SweetPotatoClient-Manager", "options-backup");
        }
        return Path.of(System.getProperty("java.io.tmpdir"), "SweetPotatoClient-Manager", "options-backup");
    }

    /**
     * 备份客户端根目录的 options.txt。
     *
     * @return 存在 options.txt 并成功备份时返回 true；文件不存在返回 false
     */
    public static boolean create(Path client) throws IOException {
        Path source = client.resolve("options.txt");
        if (!Files.isRegularFile(source)) {
            return false;
        }
        Path dir = backupDir();
        Files.createDirectories(dir);
        Path backup = dir.resolve(BACKUP_NAME);
        Path marker = dir.resolve(PATH_NAME);
        Files.copy(source, backup, StandardCopyOption.REPLACE_EXISTING);
        Files.writeString(
                marker,
                client.toAbsolutePath().normalize().toString(),
                StandardCharsets.UTF_8
        );
        return true;
    }

    /** 如果存在属于该客户端的备份，覆盖 options.txt 并清理备份。 */
    public static boolean restorePending(Path client) {
        Path dir = backupDir();
        Path backup = dir.resolve(BACKUP_NAME);
        Path marker = dir.resolve(PATH_NAME);
        if (!Files.isRegularFile(backup) || !Files.isRegularFile(marker)) {
            return false;
        }
        try {
            String expected = client.toAbsolutePath().normalize().toString();
            String target = Files.readString(marker, StandardCharsets.UTF_8).trim();
            if (!expected.equalsIgnoreCase(target)) {
                return false;
            }
            Path options = client.resolve("options.txt");
            Files.copy(backup, options, StandardCopyOption.REPLACE_EXISTING);
            Files.deleteIfExists(backup);
            Files.deleteIfExists(marker);
            return true;
        } catch (Exception e) {
            return false;
        }
    }

    public static boolean hasPending() {
        Path dir = backupDir();
        return Files.isRegularFile(dir.resolve(BACKUP_NAME))
                && Files.isRegularFile(dir.resolve(PATH_NAME));
    }
}
