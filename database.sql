-- ============================================================
-- P2PChat 点对点即时通信系统 —— 数据库初始化脚本
-- 数据库：MySQL 8.0
-- 执行方式：mysql -u root -p < database.sql
-- ============================================================

-- 创建数据库（若已存在则先删除重建，便于答辩时干净初始化）
DROP DATABASE IF EXISTS p2p_chat;
CREATE DATABASE p2p_chat DEFAULT CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;
USE p2p_chat;

-- ------------------------------------------------------------
-- 用户表：存储注册账号信息
-- ------------------------------------------------------------
CREATE TABLE users (
    id INT AUTO_INCREMENT PRIMARY KEY COMMENT '用户ID',
    username VARCHAR(50) NOT NULL UNIQUE COMMENT '用户名',
    password_hash VARCHAR(128) NOT NULL COMMENT '密码哈希(SHA256加盐)',
    nickname VARCHAR(50) DEFAULT NULL COMMENT '昵称',
    email VARCHAR(255) DEFAULT NULL COMMENT '绑定邮箱(注册验证码/改密验证,存AES密文)',
    user_code VARCHAR(20) DEFAULT NULL COMMENT '识别码(@开头+数字)',
    avatar_path VARCHAR(255) DEFAULT NULL COMMENT '头像图片本地路径',
    listen_port INT NOT NULL DEFAULT 0 COMMENT 'TCP监听端口',
    created_at DATETIME DEFAULT CURRENT_TIMESTAMP COMMENT '注册时间',
    UNIQUE KEY uk_user_code (user_code)
) ENGINE=InnoDB COMMENT='用户表';

-- ------------------------------------------------------------
-- 好友关系表：存储好友关系（双向）
-- ------------------------------------------------------------
CREATE TABLE friends (
    id INT AUTO_INCREMENT PRIMARY KEY COMMENT '关系ID',
    user_id INT NOT NULL COMMENT '用户ID',
    friend_id INT NOT NULL COMMENT '好友用户ID',
    friend_remark VARCHAR(50) DEFAULT NULL COMMENT '好友备注',
    created_at DATETIME DEFAULT CURRENT_TIMESTAMP COMMENT '添加时间',
    UNIQUE KEY uk_user_friend (user_id, friend_id),
    FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE,
    FOREIGN KEY (friend_id) REFERENCES users(id) ON DELETE CASCADE
) ENGINE=InnoDB COMMENT='好友关系表';

-- ------------------------------------------------------------
-- 消息表：存储聊天记录
-- ------------------------------------------------------------
CREATE TABLE messages (
    id BIGINT AUTO_INCREMENT PRIMARY KEY COMMENT '消息ID',
    sender_id INT NOT NULL COMMENT '发送者ID',
    receiver_id INT NOT NULL COMMENT '接收者ID',
    content TEXT NOT NULL COMMENT '消息内容',
    is_read TINYINT(1) DEFAULT 0 COMMENT '是否已读',
    is_recalled TINYINT(1) DEFAULT 0 COMMENT '是否已撤回(双方都不可见)',
    deleted_by_sender TINYINT(1) DEFAULT 0 COMMENT '发送者是否已删除(仅自己不可见)',
    deleted_by_receiver TINYINT(1) DEFAULT 0 COMMENT '接收者是否已删除(仅自己不可见)',
    sent_at DATETIME DEFAULT CURRENT_TIMESTAMP COMMENT '发送时间',
    KEY idx_sender_receiver (sender_id, receiver_id),
    FOREIGN KEY (sender_id) REFERENCES users(id) ON DELETE CASCADE,
    FOREIGN KEY (receiver_id) REFERENCES users(id) ON DELETE CASCADE
) ENGINE=InnoDB COMMENT='消息记录表';

-- ------------------------------------------------------------
-- 好友申请表：存储好友申请（申请→同意→成为好友）
-- ------------------------------------------------------------
CREATE TABLE friend_requests (
    id INT AUTO_INCREMENT PRIMARY KEY COMMENT '申请ID',
    from_user_id INT NOT NULL COMMENT '申请人ID',
    to_user_id INT NOT NULL COMMENT '被申请人ID',
    status VARCHAR(20) NOT NULL DEFAULT 'pending' COMMENT '状态: pending/accepted/rejected',
    created_at DATETIME DEFAULT CURRENT_TIMESTAMP COMMENT '申请时间',
    KEY idx_from (from_user_id),
    KEY idx_to (to_user_id),
    FOREIGN KEY (from_user_id) REFERENCES users(id) ON DELETE CASCADE,
    FOREIGN KEY (to_user_id) REFERENCES users(id) ON DELETE CASCADE
) ENGINE=InnoDB COMMENT='好友申请表';

-- ------------------------------------------------------------
-- 配置表：存储用户基本配置
-- ------------------------------------------------------------
CREATE TABLE settings (
    user_id INT PRIMARY KEY COMMENT '用户ID',
    theme VARCHAR(20) DEFAULT 'dark' COMMENT '主题',
    auto_login TINYINT(1) DEFAULT 0 COMMENT '自动登录',
    receive_notify TINYINT(1) DEFAULT 1 COMMENT '消息通知',
    FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE
) ENGINE=InnoDB COMMENT='用户配置表';

-- 完成
SELECT '数据库 p2p_chat 初始化完成' AS result;
