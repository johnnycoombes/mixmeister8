#!/usr/bin/env python3
"""Fit the bar_score() weights from `mmn bardiag` over a library.

Input: TSV, one line per track:  name  MixMeister_position(0-3)  4 × 8 features
Model: score per position s_j = w·f_j; argmax_j is chosen. Fit by softmax
(cross-entropy) with L2 regularization; accuracy measured by cross-validation.

Usage: python3 tools/ajustar_compas.py compas-rasgos.tsv
Requires numpy.
"""
import csv
import sys

import numpy as np

NAMES = ["sub attack", "bass attack", "mid attack", "treble attack",
         "harmonic change", "bar novelty", "level jump", "first beat"]


def load(path):
    names, y, X = [], [], []
    for r in csv.reader(open(path), delimiter="\t"):
        if len(r) < 2 + 32:
            continue
        names.append(r[0])
        y.append(int(r[1]))
        X.append(np.array(r[2:34], float).reshape(4, 8))
    return names, np.array(y), np.array(X)


def fit(X, y, l2=1.0, iters=4000, lr=0.5):
    mu = np.abs(X).reshape(-1, X.shape[2]).mean(0) + 1e-9
    Xs = X / mu
    w = np.zeros(X.shape[2])
    for _ in range(iters):
        s = Xs @ w                      # (n, 4)
        s -= s.max(1, keepdims=True)
        p = np.exp(s)
        p /= p.sum(1, keepdims=True)
        onehot = np.eye(4)[y]
        g = np.einsum("nj,njf->f", p - onehot, Xs) / len(y) + l2 * w / len(y)
        w -= lr * g
    return w / mu


def acc(X, y, w):
    return float(np.mean(np.argmax(X @ w, 1) == y))


def main(path):
    names, y, X = load(path)
    print(f"tracks: {len(y)}")
    print(f"current convention (first sounding beat): {np.mean(np.argmax(X[:, :, 7], 1) == y):.3f}")
    idx = np.random.default_rng(0).permutation(len(y))
    for subset, label in [(list(range(8)), "all features"), (list(range(7)), "without 'first beat'")]:
        a = []
        for k in range(10):
            te = idx[k::10]
            tr = np.setdiff1d(idx, te)
            w = fit(X[tr][:, :, subset], y[tr])
            a.append(acc(X[te][:, :, subset], y[te], w))
        print(f"{label}: 10-fold cross-validation {np.mean(a):.3f} ± {np.std(a):.3f}")
    # Engine rule: 7 features (without “first beat”) and it only leaves the convention if
    # another position wins by `margin`.
    conv = np.argmax(X[:, :, 7], 1)
    def rule(Xs, w, c, margin):
        s = Xs[:, :, :7] @ w
        b = s.argmax(1)
        i = np.arange(len(b))
        return np.where(s[i, b] - s[i, c] > margin, b, c)
    for margin in (0.5, 1.0, 1.5):
        hit = np.zeros(len(y), bool)
        for k in range(10):
            te = idx[k::10]
            tr = np.setdiff1d(idx, te)
            w = fit(X[tr][:, :, :7], y[tr])
            hit[te] = rule(X[te], w, conv[te], margin) == y[te]
        print(f"engine rule (7 features + convention), margin {margin}: cross-validation {hit.mean():.3f}")
    w = fit(X[:, :, :7], y)
    print("engine weights: {" + ", ".join(f"{v:.4f}" for v in w) + "}")
    for n, v in zip(NAMES, w):
        print(f"  {n:16s} {v:+.4f}")


if __name__ == "__main__":
    main(sys.argv[1])
